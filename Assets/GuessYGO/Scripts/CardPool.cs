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
        public string[] aliases;
        public int rank;
        public int weeklyViews;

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

        public CardArt(ResourcePackage package) => this.package = package;

        public void Add(int id, byte[] jpg)
        {
            if (roomArt.ContainsKey(id))
                return;
            var image = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (image.LoadImage(jpg, true))
                roomArt.Add(id, image);
            else
                UnityEngine.Object.Destroy(image);
        }

        public void ClearRoom()
        {
            foreach (Texture2D image in roomArt.Values)
                UnityEngine.Object.Destroy(image);
            roomArt.Clear();
        }

        public void Bind(int id, RawImage target)
        {
            if (roomArt.TryGetValue(id, out Texture2D downloaded))
            {
                target.texture = downloaded;
                target.enabled = true;
                return;
            }
            string address = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (package.IsLocationValid(address))
                target.gameObject.AddComponent<CardImageHandle>().Bind(package, address, target);
        }
    }
}
