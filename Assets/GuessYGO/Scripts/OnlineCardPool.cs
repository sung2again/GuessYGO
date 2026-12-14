using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace GuessYGO
{
    internal sealed class OnlineCardPool
    {
        private const int RankedCount = 96;
        private const int MetadataBatchSize = 100;
        private const int ParallelDownloads = 4;
        private const string RankingUrl = "https://db.ygoprodeck.com/api/v7/cardinfo.php?misc=yes";
        private const string MetadataUrl = "https://ygocdb.com/api/v0/cardset";
        private const string CardImageUrl = "https://cdn.233.momobako.com/ygopro/pics/";

        [Serializable]
        private sealed class Ranking
        {
            public RankingRow[] data;
        }

        [Serializable]
        private sealed class RankingRow
        {
            public string name;
            public Popularity[] misc_info;
        }

        [Serializable]
        private sealed class Popularity
        {
            public int konami_id;
            public int viewsweek;
            public string[] formats;
        }

        [Serializable]
        private sealed class IdRequest
        {
            public int[] cids;
        }

        [DataContract]
        private sealed class CardEntry
        {
            [DataMember] public int id;
            [DataMember] public Names text;
        }

        [DataContract]
        private sealed class Names
        {
            [DataMember] public string name;
            [DataMember] public string sc_name;
            [DataMember] public string md_name;
            [DataMember] public string jp_name;
            [DataMember] public string en_name;
        }

        private readonly Dictionary<int, Card> builtIn;
        private readonly List<UnityWebRequest> requests = new List<UnityWebRequest>();
        private readonly System.Random random = new System.Random();
        private Card[] ranked;
        private Card[] available;
        private Dictionary<int, byte[]> cachedImages;
        private double refreshAfter;

        public bool NeedsRefresh => Time.realtimeSinceStartupAsDouble >= refreshAfter;

        public OnlineCardPool(CardPool fallback)
        {
            builtIn = fallback.cards.ToDictionary(card => card.id);
            ranked = available = fallback.cards;
        }

        public RoomPool CreateRoomPool()
        {
            Card[] cards = CardPool.Shuffle(available, random).Take(RoomGame.RoomPoolSize).ToArray();
            return new RoomPool(cards, ranked, cachedImages);
        }

        public IEnumerator Refresh()
        {
            refreshAfter = double.PositiveInfinity;
            int retryMinutes = 5;
            float deadline = Time.realtimeSinceStartup + 35;
            var cards = new List<Card>(RankedCount);
            var images = new Dictionary<int, byte[]>();
            // Both stages yield only frames. Advance them here so exceptions cannot bypass cleanup.
            try
            {
                foreach (IEnumerator stage in new[] { LoadRanking(cards, deadline), PrepareImages(cards, images, deadline) })
                {
                    while (true)
                    {
                        try
                        {
                            if (!stage.MoveNext())
                                break;
                        }
                        catch (Exception error)
                        {
                            Debug.LogWarning("在线卡池更新失败，保留原有卡池。 " + error);
                            yield break;
                        }
                        yield return null;
                    }
                    if (cards.Count < RoomGame.RoomPoolSize)
                    {
                        Debug.LogWarning("在线卡池资料不足，保留原有卡池。");
                        yield break;
                    }
                }

                Card[] ready = cards.Where(card => builtIn.ContainsKey(card.id) || images.ContainsKey(card.id)).ToArray();
                if (ready.Length < RoomGame.RoomPoolSize)
                {
                    Debug.LogWarning("在线卡图不足，保留原有卡池。");
                    yield break;
                }

                // Existing rooms keep their previous catalog and image dictionary.
                ranked = cards.ToArray();
                available = ready;
                cachedImages = images;
                retryMinutes = 30;
            }
            finally
            {
                refreshAfter = Time.realtimeSinceStartupAsDouble + retryMinutes * 60;
                CancelRequests();
            }
        }

        private IEnumerator LoadRanking(List<Card> cards, float deadline)
        {
            const float idleTimeout = 12f;
            UnityWebRequest request = Begin(UnityWebRequest.Get(RankingUrl), 0);
            ulong received = 0;
            float idleDeadline = Time.realtimeSinceStartup + idleTimeout;
            while (!request.isDone && Time.realtimeSinceStartup < deadline)
            {
                ulong downloaded = request.downloadedBytes;
                if (downloaded != received)
                {
                    received = downloaded;
                    idleDeadline = Time.realtimeSinceStartup + idleTimeout;
                }
                else if (Time.realtimeSinceStartup >= idleDeadline)
                    break;
                yield return null;
            }
            string json = request.isDone && request.result == UnityWebRequest.Result.Success
                ? request.downloadHandler.text : null;
            Release(request);
            if (string.IsNullOrEmpty(json))
                yield break;

            Task<RankingRow[]> parsing = Task.Run(() => ParseRanking(json));
            while (!parsing.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (parsing.Status != TaskStatus.RanToCompletion)
            {
                if (parsing.IsFaulted)
                    Debug.LogWarning("无法解析热门卡排名。 " + parsing.Exception.GetBaseException().Message);
                yield break;
            }

            RankingRow[] rows = parsing.Result;
            var seen = new HashSet<int>();
            for (int offset = 0; offset < rows.Length && offset < MetadataBatchSize * 3 &&
                cards.Count < RankedCount && Time.realtimeSinceStartup < deadline; offset += MetadataBatchSize)
            {
                RankingRow[] batch = rows.Skip(offset).Take(MetadataBatchSize).ToArray();
                string body = JsonUtility.ToJson(new IdRequest
                {
                    cids = batch.Select(row => row.misc_info[0].konami_id).ToArray()
                });
                var post = new UnityWebRequest(MetadataUrl, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
                    downloadHandler = new DownloadHandlerBuffer()
                };
                post.SetRequestHeader("Content-Type", "application/json");
                Begin(post, 8);
                while (!post.isDone && Time.realtimeSinceStartup < deadline)
                    yield return null;
                byte[] metadata = post.isDone && post.result == UnityWebRequest.Result.Success
                    ? post.downloadHandler.data : null;
                Release(post);
                if (metadata == null || !ReadCardBatch(metadata, out var entries))
                    yield break;

                foreach (RankingRow row in batch)
                {
                    Popularity stats = row.misc_info[0];
                    if (!entries.TryGetValue(stats.konami_id.ToString(), out var entry) ||
                        entry == null || entry.id <= 0 || entry.text == null)
                        continue;
                    Names text = entry.text;
                    string name = new[] { text.sc_name, text.md_name, text.name }
                        .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                    if (name == null || !seen.Add(entry.id))
                        continue;

                    builtIn.TryGetValue(entry.id, out Card bundled);
                    string[] aliases = new[] { text.name, text.sc_name, text.md_name, text.jp_name, text.en_name, row.name }
                        .Concat(bundled?.aliases ?? Array.Empty<string>())
                        .Where(value => !string.IsNullOrWhiteSpace(value) && value != name)
                        .Distinct().ToArray();
                    cards.Add(new Card
                    {
                        id = entry.id, name = name, aliases = aliases, rank = cards.Count + 1,
                        weeklyViews = stats.viewsweek
                    });
                    if (cards.Count == RankedCount)
                        break;
                }
            }
        }

        private static RankingRow[] ParseRanking(string json)
        {
            return (JsonUtility.FromJson<Ranking>(json)?.data ?? Array.Empty<RankingRow>())
                .Where(row => row?.misc_info != null && row.misc_info.Length != 0 &&
                    row.misc_info[0]?.viewsweek > 0 && row.misc_info[0].konami_id > 0 &&
                    row.misc_info[0].formats?.Contains("OCG") == true)
                .OrderByDescending(row => row.misc_info[0].viewsweek)
                .ThenBy(row => row.misc_info[0].konami_id)
                .GroupBy(row => row.misc_info[0].konami_id)
                .Select(group => group.First()).ToArray();
        }

        private static bool ReadCardBatch(byte[] json, out Dictionary<string, CardEntry> entries)
        {
            try
            {
                var reader = new DataContractJsonSerializer(typeof(Dictionary<string, CardEntry>),
                    new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
                using var bytes = new MemoryStream(json, false);
                entries = (Dictionary<string, CardEntry>)reader.ReadObject(bytes);
                return entries != null;
            }
            catch (Exception error) when (error is SerializationException ||
                error is System.Xml.XmlException || error is InvalidDataContractException)
            {
                Debug.LogWarning("无法解析百鸽卡片资料。 " + error.Message);
                entries = null;
                return false;
            }
        }

        private IEnumerator PrepareImages(List<Card> cards, Dictionary<int, byte[]> images, float deadline)
        {
            var downloads = new List<(Card card, UnityWebRequest request)>(ParallelDownloads);
            int index = 0;
            while (Time.realtimeSinceStartup < deadline)
            {
                while (index < cards.Count && downloads.Count < ParallelDownloads)
                {
                    Card card = cards[index++];
                    if (builtIn.ContainsKey(card.id))
                        continue;
                    if (cachedImages != null && cachedImages.TryGetValue(card.id, out byte[] image))
                    {
                        images.Add(card.id, image);
                        continue;
                    }
                    var request = UnityWebRequest.Get(CardImageUrl + card.id + ".jpg");
                    downloads.Add((card, Begin(request, 7)));
                }

                if (downloads.Count == 0)
                    break;

                yield return null;
                for (int i = downloads.Count - 1; i >= 0; i--)
                {
                    (Card card, UnityWebRequest request) = downloads[i];
                    if (!request.isDone)
                        continue;
                    byte[] image = request.result == UnityWebRequest.Result.Success &&
                        request.downloadedBytes <= LanRoom.MaxCardImageBytes ? request.downloadHandler.data : null;
                    Release(request);
                    downloads.RemoveAt(i);
                    // The CDN's resized URLs return WebP. Unity can decode the JPEG originals.
                    if (image == null || image.Length < 4 || image[0] != 0xFF || image[1] != 0xD8)
                        continue;
                    images.Add(card.id, image);
                }
            }
        }

        private UnityWebRequest Begin(UnityWebRequest request, int timeout)
        {
            request.timeout = timeout;
            requests.Add(request);
            request.SendWebRequest();
            return request;
        }

        private void Release(UnityWebRequest request)
        {
            if (!request.isDone)
                request.Abort();
            requests.Remove(request);
            request.Dispose();
        }

        public void CancelRequests()
        {
            foreach (UnityWebRequest request in requests)
            {
                request.Abort();
                request.Dispose();
            }
            requests.Clear();
        }
    }
}
