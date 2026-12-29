using UnityEngine;

// Marca de un árbol que la herramienta de gradas (Grip > Circuitos > Añadir gradas y ambiente) ha desactivado porque
// estorbaba. Al volver a ejecutarla se reactiva. No hace nada en el juego.
[DisallowMultipleComponent]
public sealed class GripHiddenByStands : MonoBehaviour
{
}
