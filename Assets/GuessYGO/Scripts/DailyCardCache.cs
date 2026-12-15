using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace GuessYGO
{
    internal sealed class DailyCardCache
    {
        [Serializable]
        private sealed class Catalog
        {
            public long localDay;
            public Card[] ranked;
            public int[] selected;
        }

        private readonly string directory;
        private string CatalogPath => Path.Combine(directory, "catalog.json");
        private string ImagePath(int id) => Path.Combine(directory, "card-" + id + ".jpg");

        public DailyCardCache(string directory) => this.directory = directory;

        public RoomPool Load(out DateTime day)
        {
            day = default;
            try
            {
                if (!File.Exists(CatalogPath))
                    return null;
                var data = JsonUtility.FromJson<Catalog>(File.ReadAllText(CatalogPath));
                if (data?.ranked == null || data.selected?.Length != RoomGame.RoomPoolSize ||
                    data.selected.Distinct().Count() != RoomGame.RoomPoolSize ||
                    data.ranked.Any(card => card == null || card.id <= 0 || string.IsNullOrWhiteSpace(card.name)))
                    return null;

                var byId = data.ranked.ToDictionary(card => card.id);
                Card[] cards = data.selected.Select(id => byId[id]).ToArray();
                day = new DateTime(data.localDay).Date;
                return new RoomPool(cards, data.ranked, new Dictionary<int, byte[]>());
            }
            catch (Exception error)
            {
                Debug.LogWarning("忽略损坏的卡池缓存。 " + error.Message);
                return null;
            }
        }

        public void Save(RoomPool pool, DateTime day)
        {
            var data = new Catalog
            {
                localDay = day.Ticks,
                ranked = pool.SearchCards,
                selected = pool.Cards.Select(card => card.id).ToArray()
            };
            if (!Write(CatalogPath, Encoding.UTF8.GetBytes(JsonUtility.ToJson(data))))
                return;

            // Keep overlapping images when the daily selection changes.
            try
            {
                var keep = new HashSet<string>(data.selected.Select(ImagePath));
                foreach (string path in Directory.EnumerateFiles(directory, "card-*.jpg"))
                    if (!keep.Contains(path))
                        File.Delete(path);
            }
            catch (Exception error)
            {
                Debug.LogWarning("清理旧卡图失败。 " + error.Message);
            }
        }

        public static bool IsJpeg(byte[] bytes) => bytes != null && bytes.Length >= 4 &&
            bytes.Length <= LanRoom.MaxCardImageBytes && bytes[0] == 0xFF && bytes[1] == 0xD8 &&
            bytes[bytes.Length - 2] == 0xFF && bytes[bytes.Length - 1] == 0xD9;

        public byte[] LoadImage(int id)
        {
            try
            {
                string path = ImagePath(id);
                if (File.Exists(path))
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    if (IsJpeg(bytes))
                        return bytes;
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning("读取卡图缓存失败。 " + error.Message);
            }
            return null;
        }

        public void SaveImage(int id, byte[] bytes) => Write(ImagePath(id), bytes);

        private bool Write(string path, byte[] bytes)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string temp = path + ".tmp";
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning("写入卡池缓存失败，本次继续使用内存数据。 " + error.Message);
                return false;
            }
        }
    }
}
