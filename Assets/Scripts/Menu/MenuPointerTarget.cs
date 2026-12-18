using UnityEngine;
using UnityEngine.EventSystems;

// Avisa al menú cuando el ratón pasa por encima, pincha o arrastra (para marcar y elegir con el ratón).
public sealed class MenuPointerTarget : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler, IDragHandler
{
    public System.Action Entered;
    public System.Action<PointerEventData> Clicked;
    public System.Action<PointerEventData> Dragged;

    public void OnPointerEnter(PointerEventData eventData) => Entered?.Invoke();

    public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke(eventData);

    public void OnDrag(PointerEventData eventData) => Dragged?.Invoke(eventData);
}
