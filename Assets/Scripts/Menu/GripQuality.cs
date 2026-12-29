using UnityEngine;

// Nivel de calidad gráfica del juego. Los niveles están en Project Settings > Quality (Bajo, Medio, Alto) y cada uno usa
// su asset de URP de Assets/Settings/Calidad (resolución, antialiasing, sombras y SSAO). Lo que no va en esos assets
// (la hierba y el bloom) lo ajustan GripGrassField y RaceLighting leyendo de aquí el nivel actual.
// Los niveles los crea Assets/Editor/GripQualitySetup.cs.
public static class GripQuality
{
    public enum Level { Bajo = 0, Medio = 1, Alto = 2 }

    public static Level Current
    {
        get
        {
            string[] names = QualitySettings.names;
            int index = QualitySettings.GetQualityLevel();
            string name = index >= 0 && index < names.Length ? names[index] : string.Empty;
            switch (name)
            {
                case "Bajo":
                case "Mobile":
                    return Level.Bajo;
                case "Medio":
                    return Level.Medio;
                default:
                    return Level.Alto;
            }
        }
    }
}
