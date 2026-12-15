using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace GuessYGO
{
    // UDP is optional. TCP remains available when a network blocks broadcasts.
    internal sealed class LanDiscovery : IDisposable
    {
        [Serializable]
        internal sealed class Listing
        {
            public string id;
            public string host;
            public int players;
            public int rounds;
            public bool hints;
            public int seconds;
            [NonSerialized] public string Address;
            [NonSerialized] public double Seen;
        }

        private static readonly string Prefix = "GuessYGO/" + LanRoom.Protocol + "/";
        private static readonly byte[] Query = Encoding.UTF8.GetBytes(Prefix + "find");
        private static readonly IPEndPoint Broadcast = new IPEndPoint(IPAddress.Broadcast, LanRoom.Port);
        private static readonly IPEndPoint Local = new IPEndPoint(IPAddress.Loopback, LanRoom.Port);
        private readonly UdpClient socket;
        private readonly string id = Guid.NewGuid().ToString("N");
        private readonly List<Listing> rooms = new List<Listing>();
        private byte[] reply;
        private double nextSearch;

        public IReadOnlyList<Listing> Rooms => rooms;

        private LanDiscovery(UdpClient client) => socket = client;

        public static LanDiscovery Open(bool host)
        {
            UdpClient client = null;
            try
            {
                client = new UdpClient(host ? LanRoom.Port : 0);
                client.Client.Blocking = false;
                if (!host)
                    client.EnableBroadcast = true;
                return new LanDiscovery(client);
            }
            catch (SocketException)
            {
                client?.Dispose();
                return null;
            }
        }

        public void Advertise(RoomView room)
        {
            reply = null;
            if (room.phase != RoomPhase.Lobby || room.seats.Length >= RoomGame.MaxPlayers)
                return;
            var listing = new Listing
            {
                id = id, host = room.seats[0].name, players = room.seats.Length,
                rounds = room.rounds, hints = room.hints, seconds = room.seconds
            };
            reply = Encoding.UTF8.GetBytes(Prefix + JsonUtility.ToJson(listing));
        }

        public void Refresh()
        {
            nextSearch = Time.realtimeSinceStartupAsDouble + 2;
            Send(Query, Broadcast);
            Send(Query, Local);
        }

        private void Send(byte[] data, IPEndPoint address)
        {
            try { socket.Send(data, data.Length, address); }
            catch (SocketException) { } // Retry on the next search.
        }

        public bool Pump(bool host)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (!host && now >= nextSearch)
                Refresh();
            bool changed = !host && rooms.RemoveAll(room => now - room.Seen >= 6) > 0;
            try
            {
                for (int i = 0; i < 12 && socket.Client.Poll(0, SelectMode.SelectRead); i++)
                {
                    IPEndPoint source = null;
                    byte[] bytes = socket.Receive(ref source);
                    if (bytes.Length > 512)
                        continue;
                    string text = Encoding.UTF8.GetString(bytes);
                    if (host)
                    {
                        if (reply != null && text == Prefix + "find")
                            Send(reply, source);
                    }
                    else if (source.Port == LanRoom.Port && text.StartsWith(Prefix + "{", StringComparison.Ordinal))
                        changed |= Update(text.Substring(Prefix.Length), source.Address.ToString(), now);
                }
            }
            catch (SocketException) { }
            return changed;
        }

        private bool Update(string json, string address, double now)
        {
            Listing item;
            try { item = JsonUtility.FromJson<Listing>(json); }
            catch (ArgumentException) { return false; }
            if (item == null || !Guid.TryParseExact(item.id, "N", out _) || !RoomGame.IsValidName(item.host) ||
                item.players < 1 || item.players >= RoomGame.MaxPlayers || !RoomGame.ValidTime(item.seconds) ||
                item.rounds < RoomGame.MinRounds || item.rounds > RoomGame.MaxRounds)
                return false;

            Listing old = rooms.Find(room => room.id == item.id);
            if (old != null)
            {
                old.Seen = now;
                if (old.host == item.host && old.players == item.players && old.rounds == item.rounds &&
                    old.hints == item.hints && old.seconds == item.seconds)
                    return false;
                rooms.Remove(old);
            }
            if (rooms.Count >= 32)
                return false;
            item.Seen = now;
            item.Address = address;
            rooms.Add(item);
            return true;
        }

        public void Dispose() => socket.Dispose();
    }
}
