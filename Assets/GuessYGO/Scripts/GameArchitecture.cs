using System;
using System.Net.Sockets;
using QFramework;
using UnityEngine;

namespace GuessYGO
{
    internal sealed class GameArchitecture : Architecture<GameArchitecture>
    {
        protected override void Init()
        {
            RegisterModel(new GameUIModel());
            RegisterSystem(new RoomSystem());
        }
    }

    internal sealed class GameUIModel : AbstractModel
    {
        public readonly BindableProperty<TableState> Table = new BindableProperty<TableState>(new TableState());
        public readonly BindableProperty<Card[]> Catalog = new BindableProperty<Card[]>(Array.Empty<Card>());
        public readonly BindableProperty<DownloadState> Startup = new BindableProperty<DownloadState>();
        public readonly BindableProperty<DownloadState> Daily = new BindableProperty<DownloadState>();

        protected override void OnInit() { }
    }

    internal sealed class TableState
    {
        public RoomView Room;
        public SoloRoom Solo;
        public bool Connecting;
        public string Message;
    }

    internal readonly struct DownloadState
    {
        public readonly string Label;
        public readonly float Progress;

        public DownloadState(string label, float progress)
        {
            Label = label;
            Progress = Mathf.Clamp01(progress);
        }
    }

    internal struct DailyPoolReady { }
    internal struct TableNotice { public string Message; }
    internal struct CardArtwork { public int Id; public byte[] Bytes; }

    internal sealed class RoomSystem : AbstractSystem
    {
        private GameUIModel model;
        private LanRoom session;
        private SoloRoom solo;
        private string[] hostAddresses;
        private int hostAddressIndex;

        public bool AtHome => session == null && solo == null;
        public string HostAddress => hostAddresses[hostAddressIndex];
        public bool HasMoreAddresses => hostAddresses.Length > 1;

        protected override void OnInit() => model = this.GetModel<GameUIModel>();

        private bool TryGetRoomPool(out RoomPool pool)
        {
            if (this.GetSystem<OnlineCardPool>().TryGetRoomPool(out pool))
                return true;
            Notice("正在下载卡池，请保持联网，资料就绪后再试。");
            return false;
        }

        public void PlaySolo()
        {
            if (!AtHome || !TryGetRoomPool(out RoomPool pool))
                return;
            solo = new SoloRoom(pool);
            PublishSolo();
        }

        private void PublishSolo()
        {
            RoomView view = solo.View;
            RoomView previous = model.Table.Value.Room;
            if (view.turn != previous?.turn || view.phase != previous?.phase)
            {
                foreach (SeatView seat in view.seats)
                    if (seat.cardId != 0)
                        ShowArtwork(seat.cardId);
                if (view.phase == RoomPhase.Guessing)
                    model.Catalog.Value = solo.Choices;
            }
            model.Table.Value = new TableState { Room = view, Solo = solo };
        }

        private void ShowArtwork(int id)
        {
            if (solo.ImageFor(id) is byte[] bytes)
                this.SendEvent(new CardArtwork { Id = id, Bytes = bytes });
        }

        public void Enter(string name, string address)
        {
            if (!AtHome)
                return;
            if (!RoomGame.IsValidName(name))
            {
                Notice("昵称须为 1–16 字。");
                return;
            }

            RoomPool pool = null;
            if (address == null && !TryGetRoomPool(out pool))
                return;

            session = new LanRoom();
            session.Changed += view => model.Table.Value = new TableState { Room = view };
            session.Notice += Notice;
            session.Closed += Leave;
            session.Artwork += (id, bytes) => this.SendEvent(new CardArtwork { Id = id, Bytes = bytes });
            session.SearchCards += cards => model.Catalog.Value = cards;

            if (address != null)
            {
                model.Table.Value = new TableState { Connecting = true };
                session.Join(address, name);
                return;
            }

            try
            {
                hostAddresses = LanRoom.LocalAddresses();
                hostAddressIndex = 0;
                session.Host(pool, name);
            }
            catch (SocketException error)
            {
                Leave(error.SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? "已有房间占用端口 " + LanRoom.Port + "，可尝试加入。"
                    : "无法创建局域网房间，请检查网络。");
            }
            catch (Exception error)
            {
                Debug.LogError("房间初始化失败：" + error);
                Leave("房间初始化失败，请重新创建房间。");
            }
        }

        private void Notice(string message) => this.SendEvent(new TableNotice { Message = message });

        public void Send(RoomCommand command)
        {
            RoomView room = model.Table.Value.Room;
            if (room == null)
                return;
            Notice("");
            command.turn = room.turn;
            if (solo == null)
            {
                session?.Send(command);
                return;
            }
            string error = solo.Send(command);
            if (error == null)
                PublishSolo();
            else
                Notice(error);
        }

        public void NextAddress()
        {
            hostAddressIndex = (hostAddressIndex + 1) % hostAddresses.Length;
            model.Table.Value = new TableState { Room = model.Table.Value.Room };
        }

        public void Leave(string message = null)
        {
            session?.Dispose();
            session = null;
            solo = null;
            model.Table.Value = new TableState { Message = message };
            model.Catalog.Value = Array.Empty<Card>();
        }

        public void Pump()
        {
            session?.Pump();
            if (solo != null && solo.Tick(Time.unscaledDeltaTime))
                PublishSolo();
        }

        public void ArtworkReady(int id)
        {
            session?.ArtworkReady(id);
            if (solo != null && Array.Exists(solo.View.seats, seat => seat.cardId == id))
                ShowArtwork(id);
        }

        protected override void OnDeinit() => session?.Dispose();
    }

    internal sealed class PlaySoloCommand : AbstractCommand
    {
        protected override void OnExecute() => this.GetSystem<RoomSystem>().PlaySolo();
    }

    internal sealed class EnterRoomCommand : AbstractCommand
    {
        public string Name;
        public string Address;
        protected override void OnExecute() => this.GetSystem<RoomSystem>().Enter(Name, Address);
    }

    internal sealed class LeaveRoomCommand : AbstractCommand
    {
        protected override void OnExecute() => this.GetSystem<RoomSystem>().Leave();
    }

    internal sealed class NextAddressCommand : AbstractCommand
    {
        protected override void OnExecute() => this.GetSystem<RoomSystem>().NextAddress();
    }

    internal sealed class PlayCommand : AbstractCommand
    {
        public RoomCommand Action;
        protected override void OnExecute() => this.GetSystem<RoomSystem>().Send(Action);
    }
}
