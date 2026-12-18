using UnityEngine;

// Tipos de neumático. El agarre va respecto al del coche tal y como estaba ajustado (1 = igual que antes).
public enum TyreCompound
{
    Soft,
    Hard,
    Wet
}

public static class TyreCompounds
{
    public static string Name(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => "SOFT",
        TyreCompound.Hard => "HARD",
        _ => "LLUVIA"
    };

    public static string Letter(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => "S",
        TyreCompound.Hard => "H",
        _ => "W"
    };

    // Colores de la tele: blando rojo, duro blanco, lluvia azul.
    public static Color Color(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => new Color(0.95f, 0.22f, 0.22f),
        TyreCompound.Hard => new Color(0.95f, 0.95f, 0.95f),
        _ => new Color(0.25f, 0.58f, 1f)
    };

    // Agarre en seco y a buena temperatura.
    public static float BaseGrip(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => 1.03f,
        TyreCompound.Hard => 0.97f,
        _ => 0.9f
    };

    // Lo rápido que se gasta (multiplica al desgaste normal).
    public static float WearRate(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => 1.4f,
        TyreCompound.Hard => 0.65f,
        _ => 1f
    };

    // Temperatura (°C) a la que el neumático agarra bien.
    public static Vector2 TemperatureWindow(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => new Vector2(72f, 100f),
        TyreCompound.Hard => new Vector2(82f, 115f),
        _ => new Vector2(42f, 75f)
    };

    // Agarre que conserva con la pista totalmente mojada.
    public static float GripOnFullyWetTrack(TyreCompound compound) => compound == TyreCompound.Wet ? 0.97f : 0.6f;

    // Agarre que conserva en lo más hondo de un charco (aquaplaning).
    public static float GripInPuddle(TyreCompound compound) => compound == TyreCompound.Wet ? 0.75f : 0.35f;

    // Grados que la pista mojada enfría el neumático.
    public static float WetCooling(TyreCompound compound) => compound == TyreCompound.Wet ? 12f : 35f;

    public static TyreCompound Next(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => TyreCompound.Hard,
        TyreCompound.Hard => TyreCompound.Wet,
        _ => TyreCompound.Soft
    };
}
