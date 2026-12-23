using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Solaria
{
    /// <summary>Joystick : apparaît sous le pouce dans la moitié gauche.</summary>
    public sealed class Joystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public RectTransform ring, knob;
        public float radius = 130f;
        Vector2 origin;
        int finger = int.MinValue;

        public void OnPointerDown(PointerEventData e)
        {
            if (finger != int.MinValue) return;
            finger = e.pointerId;
            origin = e.position;
            ring.position = origin;
            knob.position = origin;
        }

        public void OnDrag(PointerEventData e)
        {
            if (e.pointerId != finger) return;
            float r = radius * ring.lossyScale.x;
            var d = Vector2.ClampMagnitude(e.position - origin, r * 1.25f);
            knob.position = origin + Vector2.ClampMagnitude(d, r);
            InputHub.TouchMove = Vector2.ClampMagnitude(d / r, 1f);
            InputHub.TouchRun = d.magnitude > r * 1.15f;          // pouce poussé au-delà du cercle : course
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.pointerId != finger) return;
            Release();
        }

        void Release()
        {
            finger = int.MinValue;
            InputHub.TouchMove = Vector2.zero;
            InputHub.TouchRun = false;
            ring.anchoredPosition = knob.anchoredPosition = new Vector2(260, 260);
        }

        void OnDisable() => Release();
    }

    /// <summary>Glisser le doigt fait tourner le regard.</summary>
    public sealed class LookArea : MonoBehaviour, IDragHandler
    {
        public void OnDrag(PointerEventData e) => InputHub.TouchLook += e.delta / Screen.height * 190f;
    }

    /// <summary>Bouton maintenu ; on peut glisser dessus pour regarder en même temps.</summary>
    public sealed class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler
    {
        public Action<bool> Held;
        public Action Pressed;
        public bool looks;
        Image image;
        Color idle;

        void Awake()
        {
            image = GetComponent<Image>();
            idle = image.color;
        }

        public void OnPointerDown(PointerEventData e)
        {
            image.color = new Color(1f, .82f, .3f, .85f);
            Held?.Invoke(true);
            Pressed?.Invoke();
        }

        public void OnPointerUp(PointerEventData e)
        {
            image.color = idle;
            Held?.Invoke(false);
        }

        public void OnDrag(PointerEventData e)
        {
            if (looks) InputHub.TouchLook += e.delta / Screen.height * 190f;
        }

        void OnDisable()
        {
            if (image != null) image.color = idle;
            Held?.Invoke(false);
        }
    }

    public sealed class Click : MonoBehaviour, IPointerClickHandler
    {
        public Action<PointerEventData> Clicked;
        public void OnPointerClick(PointerEventData e) => Clicked?.Invoke(e);
    }
}
