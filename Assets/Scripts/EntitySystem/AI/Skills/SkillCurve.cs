using System;

[Serializable]
public struct SkillCurve
{
    public float P;
    public float L0;
    public float C;

    public SkillCurve(float p, float l0, float c)
    {
        P = p;
        L0 = l0;
        C = c;
    }

    // P controls curvature, L0 is the half-response level, C bounds the bonus.
    public static SkillCurve Walk => new(1f, 25f, 0.36f);
    public static SkillCurve Run => new(1f, 25f, 0.30f);
    public static SkillCurve ProfileA => new(0.95f, 18f, 0.8f);
    public static SkillCurve ProfileB => new(1f, 16f, 0.6f);
    public static SkillCurve ProfileC => new(0.9f, 14f, 0.5f);
}
