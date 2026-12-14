using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static GuessYGO.TableCanvas;

namespace GuessYGO
{
    internal sealed class TableMotion
    {
        private sealed class Animation
        {
            public RectTransform Target;
            public float Start;
            public float Duration;
            public Action<float> Apply;
        }

        private readonly List<Animation> active = new List<Animation>();

        private static CanvasGroup GetOrAddCanvasGroup(RectTransform item)
        {
            return item.TryGetComponent<CanvasGroup>(out var group)
                ? group : item.gameObject.AddComponent<CanvasGroup>();
        }

        public void Enter(RectTransform item, Vector2 offset, float duration, float delay = 0)
        {
            Vector2 finalPosition = item.anchoredPosition;
            var group = GetOrAddCanvasGroup(item);
            Play(item, duration, delay, time =>
            {
                float eased = 1 - Mathf.Pow(1 - time, 3);
                group.alpha = eased;
                item.anchoredPosition = finalPosition + offset * (1 - eased);
            });
        }

        public void Exit(RectTransform item, Vector2 offset, float duration)
        {
            Vector2 position = item.anchoredPosition;
            var group = GetOrAddCanvasGroup(item);
            float alpha = group.alpha;
            group.blocksRaycasts = false;
            group.interactable = false;
            Play(item, duration, 0, time =>
            {
                group.alpha = alpha * (1 - time);
                item.anchoredPosition = position + offset * time;
                if (time >= 1)
                    UnityEngine.Object.Destroy(item.gameObject);
            });
        }

        public void FadeVisibility(RectTransform item, bool visible, float duration)
        {
            var group = GetOrAddCanvasGroup(item);
            float alpha = item.gameObject.activeSelf ? group.alpha : 0;
            if (!visible && !item.gameObject.activeSelf)
                return;
            item.gameObject.SetActive(true);
            Play(item, duration, 0, time =>
            {
                group.alpha = Mathf.Lerp(alpha, visible ? 1 : 0, time);
                if (!visible && time >= 1)
                    item.gameObject.SetActive(false);
            });
        }

        public void Flip(RectTransform card, RectTransform front, RectTransform back, Image glint)
        {
            Play(card, 0.42f, 0, time =>
            {
                bool showFront = time >= 0.5f;
                front.gameObject.SetActive(showFront);
                back.gameObject.SetActive(!showFront);
                float width = Mathf.Max(0.045f, Mathf.Abs(Mathf.Cos(time * Mathf.PI)));
                card.localScale = new Vector3(width, 1, 1);
                Color tint = glint.color;
                tint.a = 0.22f * Mathf.Max(0, 1 - Mathf.Abs(time - 0.57f) * 7);
                glint.color = tint;
                if (time >= 1)
                {
                    UnityEngine.Object.Destroy(back.gameObject);
                    UnityEngine.Object.Destroy(glint.gameObject);
                }
            });
        }

        public void Wipe(Image shade, RectTransform bars, Vector2 start, Vector2 end)
        {
            Play(shade.rectTransform, 0.28f, 0, time =>
            {
                Color tint = shade.color;
                tint.a = 0.54f * Mathf.Sin(Mathf.PI * time);
                shade.color = tint;
                bars.anchoredPosition = Vector2.LerpUnclamped(start, end, time);
                if (time >= 1)
                    UnityEngine.Object.Destroy(shade.gameObject);
            });
        }

        private void Play(RectTransform target, float duration, float delay, Action<float> update)
        {
            active.RemoveAll(animation => animation.Target == target);
            update(0);
            active.Add(new Animation
            {
                Target = target,
                Start = Time.unscaledTime + delay,
                Duration = duration,
                Apply = update
            });
        }

        public void Tick()
        {
            float now = Time.unscaledTime;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                Animation motion = active[i];
                if (motion.Target == null || !motion.Target.gameObject.activeInHierarchy)
                {
                    active.RemoveAt(i);
                    continue;
                }
                if (now < motion.Start)
                    continue;
                float time = Mathf.Clamp01((now - motion.Start) / motion.Duration);
                motion.Apply(time);
                if (time >= 1)
                    active.RemoveAt(i);
            }
        }
    }

    internal sealed class MenuTileFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler
    {
        private bool hover;
        private bool pressed;

        public void OnPointerEnter(PointerEventData eventData) => hover = true;
        public void OnPointerExit(PointerEventData eventData) => hover = false;
        public void OnPointerDown(PointerEventData eventData) => pressed = true;
        public void OnPointerUp(PointerEventData eventData) => pressed = false;

        private void Update()
        {
            float scale = pressed ? 0.975f : hover ? 1.018f : 1;
            float ease = 1 - Mathf.Exp(-25 * Time.unscaledDeltaTime);
            transform.localScale = Vector3.Lerp(transform.localScale, new Vector3(scale, scale, 1), ease);
        }
    }
}
