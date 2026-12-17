using Unity.Mathematics;

public static class SkillInput
{
    public static void Encode(in SkillModifiers m, float scale, float[] dst)
    {
        for (int i = 0; i < InputVectorizer.SkillSlots; i++)
        {
            float v = m.Get((SkillChannel)(i + 1));
            dst[i] = math.clamp(math.log(math.max(v, 1e-6f)) * scale, -1f, 1f);
        }
    }

    public static float[] ForColony(ColonyState colony, float[] encoded)
        => colony != null && colony.Arm == ColonyArm.SkillBlind ? null : encoded;

    public static float Index(float[] encoded)
    {
        if (encoded == null || encoded.Length == 0) return 0f;
        float sum = 0f;
        for (int i = 0; i < encoded.Length; i++) sum += math.abs(encoded[i]);
        return sum / encoded.Length;
    }
}
