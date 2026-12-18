using TMPro;
using UnityEngine;

// Contador de FPS de Opciones > Gráficos. Lo crea GameSettingsApplier.
public sealed class GripFpsCounter : MonoBehaviour
{
    public TMP_Text Target;
    private float timer;
    private int frames;

    private void Update()
    {
        frames++;
        timer += Time.unscaledDeltaTime;
        if (timer >= 0.5f && Target != null)
        {
            Target.text = $"{Mathf.RoundToInt(frames / timer)} FPS";
            frames = 0;
            timer = 0f;
        }
    }
}
