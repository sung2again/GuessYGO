using System;
using System.Linq;

namespace GuessYGO
{
    internal sealed class CardSearch
    {
        public const int SuggestionCount = 4;
        private readonly (Card card, string[] names)[] entries;

        public CardSearch(Card[] cards)
        {
            entries = cards.Select(card =>
                (card, new[] { card.name }.Concat(card.aliases ?? Array.Empty<string>())
                    .Select(Card.Normalize).Where(name => name.Length > 0).Distinct().ToArray())).ToArray();
        }

        public Card[] Find(string input, out Card exact)
        {
            string query = Card.Normalize(input);
            var matches = entries.Select(entry => (entry.card, score: MatchScore(entry.names, query)))
                .Where(match => match.score < int.MaxValue)
                .OrderBy(match => match.score)
                .ThenByDescending(match => match.card.weeklyViews)
                .ThenBy(match => match.card.rank)
                .ThenBy(match => match.card.id)
                .Take(SuggestionCount).ToArray();

            exact = matches.Length > 0 && matches[0].score == 0 && (matches.Length == 1 || matches[1].score != 0)
                ? matches[0].card : null;
            return matches.Select(match => match.card).ToArray();
        }

        private static int MatchScore(string[] names, string query)
        {
            if (query.Length == 0)
                return 1;

            int best = int.MaxValue;
            foreach (string name in names)
            {
                if (name == query)
                    return 0;
                if (name.StartsWith(query, StringComparison.Ordinal))
                    best = Math.Min(best, 1);
                else if (name.IndexOf(query, StringComparison.Ordinal) >= 0)
                    best = Math.Min(best, 2);
                else if (best > 2 && query.Length >= 3)
                {
                    int maxEdits = query.Length >= 6 ? 2 : 1;
                    // A partial name with a typo can match the beginning of a longer name.
                    int length = Math.Min(query.Length, name.Length);
                    int distance = EditDistance(query, name, length, maxEdits);
                    if (length != name.Length)
                        distance = Math.Min(distance, EditDistance(query, name, name.Length, maxEdits));
                    if (distance <= maxEdits)
                        best = Math.Min(best, 2 + distance);
                }
            }
            return best;
        }

        private static int EditDistance(string query, string name, int length, int maxEdits)
        {
            if (Math.Abs(query.Length - length) > maxEdits)
                return maxEdits + 1;

            var earlier = new int[length + 1];
            var previous = new int[length + 1];
            var current = new int[length + 1];
            for (int j = 0; j <= length; j++)
                previous[j] = j;
            for (int i = 1; i <= query.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= length; j++)
                {
                    int difference = query[i - 1] == name[j - 1] ? 0 : 1;
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + difference);
                    if (i > 1 && j > 1 && query[i - 1] == name[j - 2] && query[i - 2] == name[j - 1])
                        current[j] = Math.Min(current[j], earlier[j - 2] + 1);
                }
                (earlier, previous, current) = (previous, current, earlier);
            }
            return previous[length];
        }
    }
}
