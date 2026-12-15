using UnityEngine;
using UnityEngine.UI;

namespace GuessYGO
{
    internal sealed class CardImageHandle : MonoBehaviour
    {
        private CardArt source;
        private int cardId;
        private RawImage picture;
        private LoadingSpinner spinner;

        public void Bind(CardArt art, int id, RawImage target)
        {
            cardId = id;
            picture = target;
            picture.color = Color.clear;
            picture.enabled = true;
            spinner = LoadingSpinner.Create(target.rectTransform);
            source = art;
            source.Loaded += OnArtwork;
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
        }
    }
}
