using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using YooAsset;

namespace GuessYGO
{
    [Serializable]
    internal sealed class CardPool
    {
        public string snapshot;
        public Card[] cards;

        public static Card[] Shuffle(Card[] cards, System.Random random)
        {
            var shuffled = (Card[])cards.Clone();
            for (int i = shuffled.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }
            return shuffled;
        }
    }

    [Serializable]
    internal sealed class Card
    {
        public int id;
        public string name;
        public string types;
        public string[] aliases;
        public int rank;
        public int weeklyViews;

        public string Hint(int level)
        {
            string key = Normalize(name);
            string clue = TypeClue(level);
            // Older daily catalogs may have no type metadata.
            if (clue == null)
                clue = level == 1 ? (key.Length <= 4 ? "卡名不超过 4 字" : "卡名超过 4 字") : $"卡名 {key.Length} 字";
            if (level < 3 || key.Length < 2)
                return clue;
            return clue + " · " + key[0] + new string('□', key.Length - 1);
        }

        private string TypeClue(int level)
        {
            if (string.IsNullOrEmpty(types) || !types.StartsWith("["))
                return null;
            int end = types.IndexOf(']');
            if (end < 2)
                return null;
            string[] tags = types.Substring(1, end - 1).Split('|');
            if (level == 1)
                return tags[0];
            if (tags[0] != "怪兽")
                return (tags.Length > 1 ? tags[1] : "通常") + tags[0];

            // 百鸽格式为 [怪兽|效果|调整] 不死/炎 换行 [★3] 0/1800。
            int start = types.IndexOf('[', end + 1);
            int stop = start < 0 ? -1 : types.IndexOf(']', start);
            if (stop < 0)
                return string.Join(" · ", tags);
            string race = types.Substring(end + 1, start - end - 1).Trim();
            string rank = types.Substring(start + 1, stop - start - 1).Replace("★", "等级 ").Replace("☆", "阶级 ");
            return $"怪兽 · {race} · {rank}";
        }

        public bool Matches(string answer)
        {
            string key = Normalize(answer);
            if (key.Length == 0)
                return false;
            if (Normalize(name) == key)
                return true;
            return aliases != null && Array.Exists(aliases, alias => Normalize(alias) == key);
        }

        internal static string Normalize(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            try
            {
                value = value.Normalize(NormalizationForm.FormKC);
            }
            catch (ArgumentException)
            {
                return "";
            }
            var text = new StringBuilder();
            foreach (char character in value.ToUpperInvariant())
            {
                if (char.IsLetterOrDigit(character) || char.IsSymbol(character))
                    text.Append(character);
            }
            return text.ToString();
        }
    }

    internal sealed class CardArt
    {
        private readonly ResourcePackage package;
        private readonly Dictionary<int, Texture2D> roomArt = new Dictionary<int, Texture2D>();

        public event Action<int, Texture2D> Loaded;

        public CardArt(ResourcePackage package) => this.package = package;

        public void Add(int id, byte[] jpg)
        {
            if (roomArt.ContainsKey(id))
                return;
            var image = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (image.LoadImage(jpg, true))
            {
                roomArt.Add(id, image);
                Loaded?.Invoke(id, image);
            }
            else
                UnityEngine.Object.Destroy(image);
        }

        public void ClearRoom()
        {
            foreach (Texture2D image in roomArt.Values)
                UnityEngine.Object.Destroy(image);
            roomArt.Clear();
            Loaded = null;
        }

        public void Bind(int id, RawImage target)
        {
            if (roomArt.TryGetValue(id, out Texture2D downloaded))
            {
                target.texture = downloaded;
                target.enabled = true;
                return;
            }
            target.gameObject.AddComponent<CardImageHandle>().Bind(this, package, id, target);
        }
    }
}
