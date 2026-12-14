using UnityEngine;
using UnityEngine.UI;
using YooAsset;

namespace GuessYGO
{
    internal sealed class CardImageHandle : MonoBehaviour
    {
        private AssetHandle handle;

        public void Bind(ResourcePackage package, string address, RawImage target)
        {
            handle = package.LoadAssetAsync<Texture2D>(address);
            handle.Completed += result =>
            {
                if (target != null && result.Status == EOperationStatus.Succeeded)
                {
                    target.texture = result.AssetObject as Texture2D;
                    target.enabled = target.texture != null;
                }
            };
        }

        private void OnDestroy()
        {
            if (handle != null && handle.IsValid)
                handle.Release();
        }
    }
}
