using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using QFramework;
using UnityEngine;
using UnityEngine.Networking;

namespace GuessYGO
{
    internal sealed class OnlineCardPool : AbstractSystem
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
            [DataMember] public string types;
        }

        private readonly Dictionary<int, Card> builtIn;
        private readonly List<UnityWebRequest> requests = new List<UnityWebRequest>();
        private readonly System.Random random = new System.Random();
        private readonly DailyCardCache cache;
        private readonly GameResources resources;
        private RoomPool daily;
        private DateTime day;
        private DateTime lastAttempt;
        private double checkAfter;
        private double retryAfter;
        private bool updating;
        private int ready;
        private GameUIModel model;

        public bool LoadingMetadata { get; private set; }

        public OnlineCardPool(GameResources resources, string directory)
        {
            this.resources = resources;
            builtIn = resources.Snapshot.cards.ToDictionary(card => card.id);
            cache = new DailyCardCache(directory);
        }

        protected override void OnInit()
        {
            model = this.GetModel<GameUIModel>();
            daily = cache.Load(out day);
            if (daily != null)
            {
                foreach (Card card in daily.SearchCards)
                    if (string.IsNullOrEmpty(card.types) && builtIn.TryGetValue(card.id, out Card bundled))
                        card.types = bundled.types;
                RestoreImages();
            }
        }

        private void RestoreImages()
        {
            ready = 0;
            foreach (Card card in daily.Cards)
            {
                if (!builtIn.ContainsKey(card.id))
                {
                    byte[] bytes = cache.LoadImage(card.id);
                    if (bytes == null)
                        continue;
                    daily.Images.Add(card.id, bytes);
                }
                ready++;
            }
        }

        public RoomPool CreateRoomPool()
        {
            if (daily != null && (day == DateTime.Today || ready == RoomGame.RoomPoolSize))
                return daily;
            Card[] fallback = resources.Snapshot.cards;
            Card[] cards = CardPool.Shuffle(fallback, random).Take(RoomGame.RoomPoolSize).ToArray();
            return new RoomPool(cards, fallback, null);
        }

        public bool NeedsRefresh(bool atHome)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (updating || now < checkAfter)
                return false;
            checkAfter = now + 1;
            DateTime today = DateTime.Today;
            if (atHome && day != today)
                return lastAttempt != today || now >= retryAfter;
            // Keep serving missing images across midnight until the room closes.
            return daily != null && ready < RoomGame.RoomPoolSize && now >= retryAfter;
        }

        public IEnumerator Refresh()
        {
            updating = true;
            DateTime today = DateTime.Today;
            LoadingMetadata = day != today && this.GetSystem<RoomSystem>().AtHome;
            if (LoadingMetadata)
                lastAttempt = today;
            IEnumerator update = UpdateDaily(today);
            try
            {
                while (true)
                {
                    try
                    {
                        if (!update.MoveNext())
                            break;
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning("每日卡池更新失败，稍后重试。 " + error);
                        yield break;
                    }
                    yield return null;
                }
            }
            finally
            {
                retryAfter = Time.realtimeSinceStartupAsDouble + (LoadingMetadata ? 300 : 30);
                LoadingMetadata = false;
                updating = false;
                model.Daily.Value = default;
                CancelRequests();
            }
        }

        private IEnumerator UpdateDaily(DateTime today)
        {
            if (LoadingMetadata)
            {
                model.Daily.Value = new DownloadState("正在更新卡牌资料", 0.02f);
                var cards = new List<Card>(RankedCount);
                IEnumerator ranking = LoadRanking(cards, Time.realtimeSinceStartup + 35);
                while (ranking.MoveNext())
                    yield return null;
                if (cards.Count < RoomGame.RoomPoolSize)
                {
                    Debug.LogWarning("在线卡池资料不足，保留原有卡池。");
                    yield break;
                }

                Card[] catalog = cards.ToArray();
                Card[] selected = CardPool.Shuffle(catalog, random).Take(RoomGame.RoomPoolSize).ToArray();
                daily = new RoomPool(selected, catalog, new Dictionary<int, byte[]>());
                day = today;
                RestoreImages();
                cache.Save(daily, day);
                LoadingMetadata = false;
            }

            ReportImages();
            IEnumerator images = PrepareImages(Time.realtimeSinceStartup + 35);
            while (images.MoveNext())
                yield return null;
            if (ready != RoomGame.RoomPoolSize)
                yield break;

            if (daily.Images.Count < RoomGame.RoomPoolSize)
            {
                // YooAsset may still be fetching the built-in art in remote play mode.
                if (!resources.BackgroundFinished)
                {
                    model.Daily.Value = new DownloadState("正在准备本地卡图", 0.98f);
                    while (!resources.BackgroundFinished)
                        yield return null;
                }
                foreach (Card card in daily.Cards)
                {
                    if (!builtIn.ContainsKey(card.id))
                        continue;
                    string address = card.id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!resources.Package.IsLocationValid(address) || resources.Package.GetDownloadSize(address) > 0)
                        yield break;
                }
            }
            if (day == DateTime.Today)
                this.SendEvent<DailyPoolReady>();
        }

        private void ReportImages()
        {
            model.Daily.Value = new DownloadState($"卡图  {ready} / {RoomGame.RoomPoolSize}",
                0.25f + 0.75f * ready / RoomGame.RoomPoolSize);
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
                    model.Daily.Value = new DownloadState("正在更新卡牌资料", 0.02f + request.downloadProgress * 0.13f);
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

            model.Daily.Value = new DownloadState("正在整理卡名", 0.18f);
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
                        types = string.IsNullOrWhiteSpace(text.types) ? bundled?.types : text.types,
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

        private IEnumerator PrepareImages(float deadline)
        {
            var downloads = new List<(Card card, UnityWebRequest request)>(ParallelDownloads);
            int index = 0;
            while (Time.realtimeSinceStartup < deadline)
            {
                while (index < daily.Cards.Length && downloads.Count < ParallelDownloads)
                {
                    Card card = daily.Cards[index++];
                    if (builtIn.ContainsKey(card.id) || daily.Images.ContainsKey(card.id))
                        continue;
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
                    if (!DailyCardCache.IsJpeg(image))
                        continue;
                    daily.Images.Add(card.id, image);
                    ready++;
                    cache.SaveImage(card.id, image);
                    ReportImages();
                    this.GetSystem<RoomSystem>().ArtworkReady(card.id);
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

        protected override void OnDeinit() => CancelRequests();

        private void CancelRequests()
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
