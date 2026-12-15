using System;
using System.Collections.Generic;
using System.Linq;

namespace GuessYGO
{
    // Local seats share the LAN game's dealing, submission and scoring rules.
    internal sealed class SoloRoom
    {
        internal sealed class Speech
        {
            public int Round;
            public int Player;
            public string Speaker;
            public string Text;
            public string Outcome;
        }

        private static readonly string[] Names = { "小岚", "阿墨", "星野", "可可", "青禾", "小北", "白夜" };
        private readonly Random random = new Random();
        private readonly RoomGame game;
        private readonly RoomPool pool;
        private readonly HashSet<int> revealed = new HashSet<int>();
        private readonly List<Speech> history = new List<Speech>();
        private readonly Queue<int> waiting = new Queue<int>();
        private float delay;

        public RoomView View { get; private set; }
        public Card[] Choices { get; private set; }
        public int Clue { get; private set; }
        public IReadOnlyList<Speech> History => history;
        public Speech Latest { get; private set; }

        public SoloRoom(RoomPool roomPool)
        {
            pool = roomPool;
            game = new RoomGame(pool, "玩家");
            foreach (string name in Names)
                game.AddPlayer("AI · " + name, out _);
            View = game.ViewFor(RoomGame.HostId);
        }

        public byte[] ImageFor(int cardId) =>
            pool.Images != null && pool.Images.TryGetValue(cardId, out var image) ? image : null;

        public string Send(RoomCommand command)
        {
            if (command.action == "kick" || command.action == "reveal")
                return "单人模式下全员提交后自动翻牌。";
            return Apply(RoomGame.HostId, command);
        }

        public bool Tick(float elapsed)
        {
            if (View.phase != RoomPhase.Guessing || waiting.Count == 0)
                return false;
            delay -= elapsed;
            if (delay > 0)
                return false;

            int id = waiting.Dequeue();
            Card[] candidates = Candidates(game.ViewFor(id), game.NameLengthFor(id));
            Card guess = candidates[random.Next(candidates.Length)];
            string error = Apply(id, new RoomCommand { action = "guess", value = guess.id, turn = View.turn });
            if (error != null)
                throw new InvalidOperationException(error);
            delay = 1.5f + (float)random.NextDouble();
            return true;
        }

        private Card[] Candidates(RoomView visible, int length)
        {
            // Only the seat's public clue, other faces and completed rounds are available.
            var excluded = new HashSet<int>(revealed);
            foreach (SeatView seat in visible.seats)
                if (seat.id != visible.self)
                    excluded.Add(seat.cardId);
            return pool.Cards.Where(card => !excluded.Contains(card.id) && Card.Normalize(card.name).Length == length).ToArray();
        }

        private string Apply(int id, RoomCommand command)
        {
            string error = game.Apply(id, command, out _);
            if (error != null)
                return error;
            RoomView previous = View;
            View = game.ViewFor(RoomGame.HostId);
            if (View.phase == RoomPhase.Lobby || View.turn != previous.turn)
                Latest = null;
            if (View.turn != previous.turn)
            {
                if (View.round == 1)
                {
                    revealed.Clear();
                    history.Clear();
                }
                Clue = game.NameLengthFor(View.self);
                Choices = Candidates(View, Clue);
                waiting.Clear();
                foreach (var bot in View.seats.Where(s => s.id != View.self).OrderBy(s => random.Next()))
                    waiting.Enqueue(bot.id);
                delay = 1.8f;
                history.Add(new Speech { Round = View.round, Text = $"第 {View.round} 轮   ·   你的卡名有 {Clue} 个字" });
            }

            if (command.action == "guess" || command.action == "pass")
            {
                SeatView speaker = Array.Find(View.seats, seat => seat.id == id);
                string guess = command.value == 0 ? command.text : Array.Find(pool.SearchCards, card => card.id == command.value).name;
                Latest = new Speech
                {
                    Round = View.round,
                    Player = id,
                    Speaker = id == View.self ? "你" : speaker.name,
                    Text = command.action == "pass" ? "这轮我跳过。" : $"我猜是「{guess}」"
                };
                history.Add(Latest);
            }

            if (previous.phase == RoomPhase.Guessing && View.phase != RoomPhase.Guessing)
            {
                waiting.Clear();
                foreach (SeatView seat in View.seats)
                {
                    revealed.Add(seat.cardId);
                    Speech line = history.LastOrDefault(item => item.Round == View.round && item.Player == seat.id);
                    if (line != null)
                        line.Outcome = seat.correct ? "猜中 +1" : seat.passed ? "跳过" : "猜错";
                }
                SeatView self = Array.Find(View.seats, seat => seat.id == View.self);
                history.Add(new Speech { Round = View.round, Text = "翻牌   ·   你的卡是「" + self.cardName + "」" });
            }
            return null;
        }
    }
}
