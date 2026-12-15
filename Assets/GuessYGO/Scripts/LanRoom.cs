using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace GuessYGO
{
    internal sealed class LanRoom : IDisposable
    {
        public const int Port = 37428;
        internal const int Protocol = 5;
        internal const int MaxCardImageBytes = 256 * 1024;
        private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(8);
        private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(20);

        private sealed class Guest
        {
            public int Id;
            public bool SentCatalog;
            public DateTime Heard = DateTime.UtcNow;
            public readonly HashSet<int> SentArt = new HashSet<int>();
        }

        private readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();
        private readonly ConcurrentDictionary<WirePeer, byte> sockets = new ConcurrentDictionary<WirePeer, byte>();
        private readonly Dictionary<WirePeer, Guest> guests = new Dictionary<WirePeer, Guest>();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly HashSet<int> localArt = new HashSet<int>();
        private readonly Dictionary<int, string> artMessages = new Dictionary<int, string>();
        private Dictionary<int, byte[]> roomArt;
        private string catalogMessage;
        private RoomGame game;
        private TcpListener listener;
        private LanDiscovery discovery;
        private WirePeer connection;
        private DateTime heard;
        private DateTime nextHeartbeat;
        private DateTime nextExpiryCheck;
        private bool welcomed;
        private volatile bool disposed;

        public event Action<RoomView> Changed;
        public event Action<string> Notice;
        public event Action<string> Closed;
        public event Action<int, byte[]> Artwork;
        public event Action<Card[]> SearchCards;

        public void Host(RoomPool pool, string name)
        {
            game = new RoomGame(pool, name);
            roomArt = pool.Images;
            catalogMessage = JsonUtility.ToJson(new RoomMessage { kind = "catalog", searchCards = pool.SearchCards });
            SearchCards?.Invoke(pool.SearchCards);
            listener = new TcpListener(IPAddress.Any, Port);
            listener.Start(RoomGame.MaxPlayers);
            discovery = LanDiscovery.Open(host: true);
            _ = Accept(listener);
            Publish();
        }

        public void Join(string address, string name)
        {
            heard = DateTime.UtcNow;
            _ = Connect(address, name);
        }

        public void Pump()
        {
            if (disposed)
                return;
            discovery?.Pump(host: true);
            if (game != null && game.Tick())
                Publish();
            for (int i = 0; i < 128 && !disposed && events.TryDequeue(out Action action); i++)
                action();
            if (disposed)
                return;

            DateTime now = DateTime.UtcNow;
            if (game != null)
            {
                if (now < nextExpiryCheck)
                    return;
                nextExpiryCheck = now.AddSeconds(1);
                var expired = new List<WirePeer>();
                foreach (var pair in guests)
                {
                    TimeSpan timeout = pair.Value.Id == 0 ? HandshakeTimeout : HeartbeatTimeout;
                    if (now - pair.Value.Heard > timeout)
                        expired.Add(pair.Key);
                }
                foreach (WirePeer peer in expired)
                    RemoveGuest(peer);
            }
            else if (now - heard > (welcomed ? HeartbeatTimeout : HandshakeTimeout))
            {
                Disconnect(welcomed ? "与房主的连接已超时。" : "连接超时，请检查房主地址和局域网。");
            }
            else if (welcomed && now >= nextHeartbeat)
            {
                nextHeartbeat = now + HeartbeatInterval;
                Send(new RoomCommand { action = "ping" });
            }
        }

        public void Send(RoomCommand command)
        {
            if (game != null)
                Apply(RoomGame.HostId, command, null);
            else
                connection?.Send(JsonUtility.ToJson(command));
        }

        public static string[] LocalAddresses()
        {
            var addresses = new List<string>();
            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up ||
                        adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;
                    foreach (UnicastIPAddressInformation entry in adapter.GetIPProperties().UnicastAddresses)
                    {
                        byte[] bytes = entry.Address.GetAddressBytes();
                        if (entry.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !IPAddress.IsLoopback(entry.Address) && !(bytes[0] == 169 && bytes[1] == 254))
                        {
                            string address = entry.Address.ToString();
                            if (!addresses.Contains(address))
                                addresses.Add(address);
                        }
                    }
                }
            }
            catch (NetworkInformationException)
            {
                // Loopback still allows a second client on the same machine.
            }
            return addresses.Count > 0 ? addresses.ToArray() : new[] { IPAddress.Loopback.ToString() };
        }

        private async Task Accept(TcpListener source)
        {
            try
            {
                while (!disposed)
                {
                    TcpClient socket = await source.AcceptTcpClientAsync().ConfigureAwait(false);
                    if (sockets.Count >= RoomGame.MaxPlayers + 4)
                    {
                        socket.Dispose();
                        continue;
                    }
                    WirePeer peer = Track(socket, receiveArt: false);
                    events.Enqueue(() =>
                    {
                        guests.Add(peer, new Guest());
                        peer.Start(
                            text => QueueMessage(peer, () => FromGuest(peer, text)),
                            () => events.Enqueue(() => RemoveGuest(peer)));
                    });
                }
            }
            catch (Exception error) when (error is SocketException || error is ObjectDisposedException)
            {
                if (!disposed)
                    events.Enqueue(() => Disconnect("局域网房间监听已中断。"));
            }
        }

        private async Task Connect(string address, string name)
        {
            var socket = new TcpClient(AddressFamily.InterNetwork);
            using (lifetime.Token.Register(socket.Close))
            {
                try
                {
                    await socket.ConnectAsync(address, Port).ConfigureAwait(false);
                    if (disposed)
                        return;
                    WirePeer peer = Track(socket, receiveArt: true);
                    events.Enqueue(() =>
                    {
                        connection = peer;
                        heard = DateTime.UtcNow;
                        peer.Start(
                            text => QueueMessage(peer, () => FromHost(text)),
                            () => events.Enqueue(() => Disconnect("与房主断开连接。")));
                        peer.Send(JsonUtility.ToJson(new RoomCommand { action = "hello", text = name, value = Protocol }));
                    });
                }
                catch (Exception error) when (error is SocketException || error is ObjectDisposedException || error is ArgumentException)
                {
                    socket.Dispose();
                    if (!disposed)
                        events.Enqueue(() => Disconnect("无法连接，请检查房主地址和局域网。"));
                }
            }
        }

        private WirePeer Track(TcpClient socket, bool receiveArt)
        {
            var peer = new WirePeer(socket, closed => sockets.TryRemove(closed, out _), receiveArt);
            sockets.TryAdd(peer, 0);
            if (disposed)
                peer.Dispose();
            return peer;
        }

        private void QueueMessage(WirePeer peer, Action process)
        {
            if (!peer.TryQueueIncoming())
                return;
            events.Enqueue(() =>
            {
                peer.ConsumeIncoming();
                process();
            });
        }

        private void FromGuest(WirePeer peer, string text)
        {
            if (!guests.TryGetValue(peer, out Guest guest))
                return;
            RoomCommand command;
            try
            {
                command = JsonUtility.FromJson<RoomCommand>(text);
            }
            catch (ArgumentException)
            {
                RemoveGuest(peer);
                return;
            }

            guest.Heard = DateTime.UtcNow;
            if (guest.Id == 0)
            {
                if (command == null || command.action != "hello" || command.value != Protocol)
                {
                    CloseGuest(peer, "客户端版本不兼容。");
                    return;
                }
                string error = game.AddPlayer(command.text, out guest.Id);
                if (error == null)
                    Publish();
                else
                    CloseGuest(peer, error);
            }
            else if (command?.action == "ping")
            {
                peer.Send("{}");
            }
            else
            {
                Apply(guest.Id, command, peer);
            }
        }

        private void FromHost(string text)
        {
            RoomMessage message;
            try
            {
                message = JsonUtility.FromJson<RoomMessage>(text);
            }
            catch (ArgumentException)
            {
                Disconnect("收到无法识别的房间消息。");
                return;
            }
            if (message == null)
                return;
            heard = DateTime.UtcNow;
            if (message.kind == "closed")
                Disconnect(message.notice);
            else if (message.kind == "view" && message.view?.seats != null)
            {
                welcomed = true;
                Changed?.Invoke(message.view);
            }
            else if (message.kind == "notice")
                Notice?.Invoke(message.notice);
            else if (message.kind == "catalog" && message.searchCards != null)
                SearchCards?.Invoke(message.searchCards);
            else if (welcomed && message.kind == "art" && message.cardId > 0 && !string.IsNullOrEmpty(message.image))
            {
                try
                {
                    byte[] bytes = Convert.FromBase64String(message.image);
                    if (bytes.Length <= MaxCardImageBytes)
                        Artwork?.Invoke(message.cardId, bytes);
                }
                catch (FormatException)
                {
                    Disconnect("收到无法识别的卡图消息。");
                }
            }
        }

        private void Apply(int sender, RoomCommand command, WirePeer origin)
        {
            if (game.Tick())
                Publish();
            string error = game.Apply(sender, command, out int kicked);
            if (error != null)
            {
                if (origin == null)
                    Notice?.Invoke(error);
                else
                    origin.Send(JsonUtility.ToJson(new RoomMessage { kind = "notice", notice = error }));
                return;
            }
            if (kicked != 0)
            {
                WirePeer target = null;
                foreach (var pair in guests)
                {
                    if (pair.Value.Id == kicked)
                    {
                        target = pair.Key;
                        break;
                    }
                }
                if (target != null)
                    CloseGuest(target, "你已被房主移出房间。");
            }
            if (command.action == "hint")
            {
                RoomView personal = game.ViewFor(sender);
                if (origin == null)
                    Changed?.Invoke(personal);
                else
                    origin.Send(JsonUtility.ToJson(new RoomMessage { kind = "view", view = personal }));
                return;
            }
            Publish();
        }

        public void ArtworkReady(int id)
        {
            // Reuse per-seat visibility and deduplication without resetting the player's input.
            if (!disposed && roomArt != null && roomArt.ContainsKey(id))
                Publish(artOnly: true);
        }

        private void Publish(bool artOnly = false)
        {
            foreach (var pair in guests)
            {
                Guest guest = pair.Value;
                if (guest.Id == 0)
                    continue;
                if (!guest.SentCatalog && catalogMessage != null)
                {
                    pair.Key.Send(catalogMessage);
                    guest.SentCatalog = true;
                }
                RoomView view = game.ViewFor(guest.Id);
                if (!artOnly)
                    pair.Key.Send(JsonUtility.ToJson(new RoomMessage { kind = "view", view = view }));
                if (roomArt != null)
                {
                    foreach (SeatView seat in view.seats)
                    {
                        if (!roomArt.TryGetValue(seat.cardId, out byte[] bytes) || !guest.SentArt.Add(seat.cardId))
                            continue;
                        if (!artMessages.TryGetValue(seat.cardId, out string message))
                        {
                            message = JsonUtility.ToJson(new RoomMessage
                            {
                                kind = "art", cardId = seat.cardId, image = Convert.ToBase64String(bytes)
                            });
                            artMessages.Add(seat.cardId, message);
                        }
                        pair.Key.Send(message);
                    }
                }
            }
            RoomView hostView = game.ViewFor(RoomGame.HostId);
            if (roomArt != null)
            {
                foreach (SeatView seat in hostView.seats)
                {
                    if (roomArt.TryGetValue(seat.cardId, out byte[] bytes) && localArt.Add(seat.cardId))
                        Artwork?.Invoke(seat.cardId, bytes);
                }
            }
            if (!artOnly)
            {
                discovery?.Advertise(hostView);
                Changed?.Invoke(hostView);
            }
        }

        private void CloseGuest(WirePeer peer, string notice)
        {
            guests.Remove(peer);
            peer.Send(JsonUtility.ToJson(new RoomMessage { kind = "closed", notice = notice }), close: true);
        }

        private void RemoveGuest(WirePeer peer)
        {
            peer.Dispose();
            if (guests.TryGetValue(peer, out Guest guest))
            {
                guests.Remove(peer);
                if (guest.Id != 0 && game.RemovePlayer(guest.Id))
                    Publish();
            }
        }

        private void Disconnect(string message)
        {
            if (disposed)
                return;
            Dispose();
            Closed?.Invoke(message);
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            discovery?.Dispose();
            listener?.Stop();
            lifetime.Cancel();
            foreach (WirePeer peer in sockets.Keys)
                peer.Dispose();
            guests.Clear();
        }
    }

    internal sealed class WirePeer : IDisposable
    {
        private const int MaxCommandBytes = 16 * 1024;
        private const int MaxPayload = 384 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        private readonly TcpClient socket;
        private readonly int maxReceiveBytes;
        private readonly Action<WirePeer> untrack;
        private readonly ConcurrentQueue<(byte[] bytes, bool close)> outgoing =
            new ConcurrentQueue<(byte[], bool)>();
        private readonly SemaphoreSlim ready = new SemaphoreSlim(0);
        private readonly CancellationTokenSource stopped = new CancellationTokenSource();
        private Action closed;
        private int disposed;
        private int pending;
        private int incoming;

        public WirePeer(TcpClient socket, Action<WirePeer> untrack, bool receiveArt)
        {
            this.socket = socket;
            this.untrack = untrack;
            maxReceiveBytes = receiveArt ? MaxPayload : MaxCommandBytes;
        }

        public void Start(Action<string> received, Action onClosed)
        {
            closed = onClosed;
            if (Volatile.Read(ref disposed) != 0)
                return;
            try
            {
                socket.NoDelay = true;
                NetworkStream stream = socket.GetStream();
                _ = Read(stream, received);
                _ = Write(stream);
            }
            catch (Exception error) when (error is SocketException || error is ObjectDisposedException || error is InvalidOperationException)
            {
                Dispose();
            }
        }

        public void Send(string text, bool close = false)
        {
            if (Volatile.Read(ref disposed) != 0)
                return;
            byte[] payload = Encoding.UTF8.GetBytes(text);
            if (payload.Length > MaxPayload || Interlocked.Increment(ref pending) > 32)
            {
                Dispose();
                return;
            }
            outgoing.Enqueue((payload, close));
            ready.Release();
        }

        public bool TryQueueIncoming()
        {
            if (Interlocked.Increment(ref incoming) <= 32)
                return true;
            Dispose();
            return false;
        }

        public void ConsumeIncoming() => Interlocked.Decrement(ref incoming);

        private async Task Read(NetworkStream stream, Action<string> received)
        {
            var header = new byte[4];
            try
            {
                while (await ReadExactly(stream, header).ConfigureAwait(false))
                {
                    int length = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
                    if (length < 1 || length > maxReceiveBytes)
                        break;
                    var payload = new byte[length];
                    if (!await ReadExactly(stream, payload).ConfigureAwait(false))
                        break;
                    received(Utf8.GetString(payload));
                }
            }
            catch (Exception error) when (error is IOException || error is OperationCanceledException ||
                                          error is ObjectDisposedException || error is DecoderFallbackException)
            {
            }
            finally
            {
                Dispose();
            }
        }

        private async Task<bool> ReadExactly(NetworkStream stream, byte[] buffer)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int count = await stream.ReadAsync(buffer, offset, buffer.Length - offset, stopped.Token)
                    .ConfigureAwait(false);
                if (count == 0)
                    return false;
                offset += count;
            }
            return true;
        }

        private async Task Write(NetworkStream stream)
        {
            try
            {
                while (true)
                {
                    await ready.WaitAsync(stopped.Token).ConfigureAwait(false);
                    if (!outgoing.TryDequeue(out var frame))
                        continue;
                    Interlocked.Decrement(ref pending);
                    int length = frame.bytes.Length;
                    var header = new[] { (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length };
                    await stream.WriteAsync(header, 0, header.Length, stopped.Token).ConfigureAwait(false);
                    await stream.WriteAsync(frame.bytes, 0, length, stopped.Token).ConfigureAwait(false);
                    if (frame.close)
                        break;
                }
            }
            catch (Exception error) when (error is IOException || error is OperationCanceledException || error is ObjectDisposedException)
            {
            }
            finally
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            stopped.Cancel();
            socket.Dispose();
            untrack(this);
            closed?.Invoke();
        }
    }
}
