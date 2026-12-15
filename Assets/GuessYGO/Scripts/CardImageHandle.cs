using UnityEngine;
using UnityEngine.UI;
using YooAsset;

namespace GuessYGO
{
    internal sealed class CardImageHandle : MonoBehaviour
    {
        private AssetHandle handle;
        private CardArt source;
        private int cardId;
        private RawImage picture;
        private LoadingSpinner spinner;

        public void Bind(CardArt art, ResourcePackage package, int id, RawImage target)
        {
            cardId = id;
            picture = target;
            picture.color = Color.clear;
            picture.enabled = true;
            spinner = LoadingSpinner.Create(target.rectTransform);
            source = art;
            source.Loaded += OnArtwork;
            string address = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (package.IsLocationValid(address))
            {
                handle = package.LoadAssetAsync<Texture2D>(address);
                handle.Completed += OnLoaded;
            }
        }

        private void OnLoaded(AssetHandle result)
        {
            if (result.Status == EOperationStatus.Succeeded)
                OnArtwork(cardId, result.AssetObject as Texture2D);
        }

        private void OnArtwork(int id, Texture2D texture)
        {
            if (id != cardId || picture == null || texture == null || picture.texture != null)
                return;
            picture.texture = texture;
            picture.color = Color.white;
            source.Loaded -= OnArtwork;
            Destroy(spinner.gameObject);
        }

        private void OnDestroy()
        {
            if (source != null)
                source.Loaded -= OnArtwork;
            if (handle != null && handle.IsValid)
            {
                handle.Completed -= OnLoaded;
                handle.Release();
            }
        }
    }
}
