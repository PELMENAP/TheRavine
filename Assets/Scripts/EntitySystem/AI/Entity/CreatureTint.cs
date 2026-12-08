using UnityEngine;

public sealed class CreatureTint
{
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly MaterialPropertyBlock Block = new();

    private Renderer[] _renderers = System.Array.Empty<Renderer>();
    private int _key = int.MinValue;

    public void Bind(Renderer[] renderers)
    {
        _renderers = renderers ?? System.Array.Empty<Renderer>();
        _key = int.MinValue;
    }

    public bool Apply(int colonyId, float ageFraction)
    {
        int key = ColonyPhenotype.TintKey(colonyId, ageFraction);
        if (key == _key) return false;
        _key = key;

        var rgb = ColonyPhenotype.Tint(ColonyPhenotype.KeyColony(key), ColonyPhenotype.KeyAge(key));
        var color = new Color(rgb.x, rgb.y, rgb.z, 1f);
        Block.SetColor(ColorId, color);
        Block.SetColor(BaseColorId, color);
        for (int i = 0; i < _renderers.Length; i++)
            if (_renderers[i] != null) _renderers[i].SetPropertyBlock(Block);
        return true;
    }
}
