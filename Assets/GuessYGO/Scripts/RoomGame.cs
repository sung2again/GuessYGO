using System;
using System.Collections.Generic;

namespace GuessYGO
{
    internal enum RoomPhase { Lobby, Guessing, Reveal, Results }

    [Serializable]
    internal sealed class RoomView
    {
        public RoomPhase phase;
        public int self;
        public int host;
        public int round;
        public int rounds;
        public int turn;
        public bool hints;
        public int hintLevel;
        public string hint;
        public int seconds;
        public float remaining;
        public bool timedOut;
        public string result;
        public int poolCount;
        public string poolStatus;
        public SeatView[] seats;
    }

    [Serializable]
    internal sealed class SeatView
    {
        public int id;
        public string name;
        public int score;
        public bool submitted;
        public int points;
        public bool correct;
        public bool passed;
        public int cardId;
        public string cardName;
    }

    [Serializable]
    internal sealed class RoomCommand
    {
        public string action;
        public string text;
        public int value;
        public int turn;
    }

    [Serializable]
    internal sealed class RoomMessage
    {
        public string kind;
        public RoomView view;
        public string notice;
        public int cardId;
        public string image;
        public Card[] searchCards;
    }

    internal sealed class RoomPool
    {
        public readonly Card[] Cards;
        public readonly Card[] SearchCards;
        public readonly Dictionary<int, byte[]> Images;

        public RoomPool(Card[] cards, Card[] searchCards, Dictionary<int, byte[]> images)
        {
            Cards = cards;
            SearchCards = searchCards;
            Images = images;
        }
    }

    internal sealed class RoomGame
    {
        public const int MaxPlayers = 8;
        public const int HostId = 1;
        private const int MinPlayers = 2;
        public const int MinRounds = 5;
        public const int MaxRounds = 8;
        public const int RoomPoolSize = MaxPlayers * MaxRounds;

        private sealed class Seat
        {
            public int Id;
            public string Name;
            public Card Card;
            public int Score;
            public int HintLevel;
            public bool Submitted;
            public bool Correct;
            public bool Passed;
        }

        private readonly List<Seat> seats = new List<Seat>(MaxPlayers);
        private readonly Card[] pool;
        private readonly HashSet<int> answerIds = new HashSet<int>();
        private readonly string poolStatus;
        private readonly Random random = new Random();
        private Card[] deck;
        private int deckPosition;
        private int nextId = HostId;
        private int rounds = MinRounds;
        private int round;
        private int turn;
        private RoomPhase phase;
        private string result;
        private bool hints;
        private int seconds;
        private readonly Func<double> now;
        private double deadline;
        private bool timedOut;

        public static bool ValidTime(int value) => value == 0 || value == 30 || value == 60 || value == 90;
        public static int Points(int level) => Math.Max(1, 3 - level);

        private static double Clock() => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;

        public RoomGame(RoomPool roomPool, string hostName, Func<double> clock = null)
        {
            now = clock ?? Clock;
            pool = roomPool.Cards;
            poolStatus = (roomPool.Images == null ? "内置热门卡池 · " : "在线热门卡池 · ") + pool.Length + " 张";
            foreach (Card card in roomPool.SearchCards)
                answerIds.Add(card.id);
            AddPlayer(hostName, out _);
        }

        public static bool IsValidName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 16 &&
                !Array.Exists(name.ToCharArray(), char.IsControl);
        }

        public string AddPlayer(string name, out int playerId)
        {
            playerId = 0;
            if (phase != RoomPhase.Lobby)
                return "本局已开始，请等房主返回大厅。";
            if (seats.Count >= MaxPlayers)
                return "房间已满（最多 8 人）。";
            if (!IsValidName(name))
                return "昵称须为 1–16 字。";
            name = name.Trim();
            if (seats.Exists(seat => string.Equals(seat.Name, name, StringComparison.OrdinalIgnoreCase)))
                return "这个昵称已被使用。";
            playerId = nextId++;
            seats.Add(new Seat { Id = playerId, Name = name });
            return null;
        }

        public bool RemovePlayer(int playerId)
        {
            if (playerId == HostId || seats.RemoveAll(seat => seat.Id == playerId) == 0)
                return false;

            if (phase == RoomPhase.Guessing || phase == RoomPhase.Reveal)
            {
                if (seats.Count < MinPlayers)
                    Finish("剩余人数不足 2 人");
                else if (phase == RoomPhase.Guessing && seats.TrueForAll(seat => seat.Submitted))
                    Reveal();
            }
            return true;
        }

        public bool Tick()
        {
            if (phase != RoomPhase.Guessing || seconds == 0 || now() < deadline)
                return false;
            timedOut = true;
            Reveal();
            return true;
        }

        public string Apply(int playerId, RoomCommand command, out int kicked)
        {
            kicked = 0;
            Seat sender = seats.Find(seat => seat.Id == playerId);
            if (sender == null)
                return "你已离开房间。";
            if (command == null)
                return "无法识别操作。";
            if (command.action == "hint" || command.action == "guess" || command.action == "pass")
                return Submit(sender, command);
            if (playerId != HostId)
                return "只有房主可以执行此操作。";

            switch (command.action)
            {
                case "kick":
                    if (RemovePlayer(command.value))
                    {
                        kicked = command.value;
                        return null;
                    }
                    return "无法移除此玩家。";
                case "hints":
                    if (phase != RoomPhase.Lobby || (command.value != 0 && command.value != 1))
                        break;
                    hints = command.value == 1;
                    return null;
                case "timer":
                    if (phase != RoomPhase.Lobby || !ValidTime(command.value))
                        break;
                    seconds = command.value;
                    return null;
                case "rounds":
                    if (phase == RoomPhase.Lobby && command.value >= MinRounds && command.value <= MaxRounds)
                    {
                        rounds = command.value;
                        return null;
                    }
                    break;
                case "start":
                    if (phase != RoomPhase.Lobby)
                        break;
                    if (seats.Count < MinPlayers)
                        return "至少 2 名玩家才能开局。";
                    if (pool.Length < rounds * seats.Count)
                        return "热门卡池未加载或卡牌不足。";
                    Start();
                    return null;
                case "reveal":
                    if (phase == RoomPhase.Guessing && command.turn == turn)
                    {
                        Reveal();
                        return null;
                    }
                    break;
                case "next":
                    if (phase == RoomPhase.Reveal && command.turn == turn)
                    {
                        if (round == rounds)
                            Finish("全部轮次已完成");
                        else
                            Deal();
                        return null;
                    }
                    break;
                case "end":
                    if (phase == RoomPhase.Reveal || phase == RoomPhase.Guessing)
                    {
                        Finish("房主已结束对局");
                        return null;
                    }
                    break;
                case "lobby":
                    if (phase == RoomPhase.Results)
                    {
                        phase = RoomPhase.Lobby;
                        round = 0;
                        result = null;
                        timedOut = false;
                        foreach (Seat seat in seats)
                        {
                            seat.Card = null;
                            seat.Score = 0;
                            seat.Submitted = false;
                            seat.Correct = false;
                            seat.Passed = false;
                        }
                        return null;
                    }
                    break;
            }
            return "当前阶段无法执行此操作。";
        }

        internal int NameLengthFor(int playerId) =>
            Card.Normalize(seats.Find(seat => seat.Id == playerId).Card.name).Length;

        public RoomView ViewFor(int playerId)
        {
            Seat viewer = seats.Find(seat => seat.Id == playerId);
            int level = phase == RoomPhase.Guessing ? viewer.HintLevel : 0;
            var visibleSeats = new SeatView[seats.Count];
            for (int i = 0; i < seats.Count; i++)
            {
                Seat seat = seats[i];
                bool showCard = seat.Card != null &&
                    (phase == RoomPhase.Reveal || phase == RoomPhase.Results ||
                    (phase == RoomPhase.Guessing && seat.Id != playerId));
                bool showOutcome = phase == RoomPhase.Reveal || phase == RoomPhase.Results;
                visibleSeats[i] = new SeatView
                {
                    id = seat.Id,
                    name = seat.Name,
                    score = seat.Score,
                    submitted = seat.Submitted,
                    points = showOutcome && seat.Correct ? ScoreFor(seat) : 0,
                    correct = showOutcome && seat.Correct,
                    passed = showOutcome && seat.Passed,
                    cardId = showCard ? seat.Card.id : 0,
                    cardName = showCard ? seat.Card.name : null
                };
            }
            return new RoomView
            {
                phase = phase,
                self = playerId,
                host = HostId,
                round = round,
                rounds = rounds,
                turn = turn,
                hints = hints,
                hintLevel = level,
                hint = level > 0 ? viewer.Card.Hint(level) : null,
                seconds = seconds,
                remaining = seconds > 0 && phase == RoomPhase.Guessing ? (float)Math.Max(0, deadline - now()) : 0,
                timedOut = timedOut,
                result = result,
                poolCount = pool.Length,
                poolStatus = poolStatus,
                seats = visibleSeats
            };
        }

        private void Start()
        {
            deck = CardPool.Shuffle(pool, random);
            deckPosition = 0;
            round = 0;
            foreach (Seat seat in seats)
                seat.Score = 0;
            Deal();
        }

        private void Deal()
        {
            round++;
            turn++;
            phase = RoomPhase.Guessing;
            timedOut = false;
            deadline = now() + seconds;
            foreach (Seat seat in seats)
            {
                seat.Card = deck[deckPosition++];
                seat.HintLevel = 0;
                seat.Submitted = false;
                seat.Correct = false;
                seat.Passed = false;
            }
        }

        private string Submit(Seat seat, RoomCommand command)
        {
            if (phase != RoomPhase.Guessing || command.turn != turn)
                return "本轮已停止收牌。";
            if (seat.Submitted)
                return "你已经提交过本轮答案。";
            if (command.action == "hint")
            {
                if (!hints || command.value != seat.HintLevel + 1 || command.value > 3)
                    return "当前无法获取这条提示。";
                seat.HintLevel++;
                return null;
            }
            bool pass = command.action == "pass";
            if (!pass)
            {
                if (command.value != 0 && !answerIds.Contains(command.value))
                    return "请从候选卡牌中选择答案。";
                if (command.value == 0 && (string.IsNullOrWhiteSpace(command.text) || command.text.Length > 100))
                    return "请输入 1–100 字的卡名。";
            }

            seat.Submitted = true;
            seat.Passed = pass;
            seat.Correct = !pass && (command.value != 0 ? seat.Card.id == command.value : seat.Card.Matches(command.text));
            if (seats.TrueForAll(player => player.Submitted))
                Reveal();
            return null;
        }

        private int ScoreFor(Seat seat) => hints ? Points(seat.HintLevel) : 1;

        private void Reveal()
        {
            foreach (Seat seat in seats)
            {
                if (!seat.Submitted)
                    seat.Passed = true;
                if (seat.Correct)
                    seat.Score += ScoreFor(seat);
            }
            phase = RoomPhase.Reveal;
        }

        private void Finish(string reason)
        {
            if (phase == RoomPhase.Guessing)
                Reveal();
            result = reason;
            phase = RoomPhase.Results;
        }
    }
}
