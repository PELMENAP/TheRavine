using UnityEngine;

public sealed class CreatureTint
{
    private static MaterialPropertyBlock _block;
    private static int _colorId;
    private static int _baseColorId;

    private Renderer[] _renderers = System.Array.Empty<Renderer>();
    private int _key = int.MinValue;

    public void Bind(Renderer[] renderers)
    {
        _renderers = renderers ?? System.Array.Empty<Renderer>();
        _key = int.MinValue;

        if (_renderers.Length == 0 || _block != null) return;
        _colorId = Shader.PropertyToID("_Color");
        _baseColorId = Shader.PropertyToID("_BaseColor");
        _block = new MaterialPropertyBlock();
    }

    public bool Apply(int colonyId, float ageFraction)
    {
        int key = ColonyPhenotype.TintKey(colonyId, ageFraction);
        if (key == _key) return false;
        _key = key;
        if (_renderers.Length == 0) return true;

        var rgb = ColonyPhenotype.Tint(ColonyPhenotype.KeyColony(key), ColonyPhenotype.KeyAge(key));
        var color = new Color(rgb.x, rgb.y, rgb.z, 1f);
        _block.SetColor(_colorId, color);
        _block.SetColor(_baseColorId, color);
        for (int i = 0; i < _renderers.Length; i++)
            if (_renderers[i] != null) _renderers[i].SetPropertyBlock(_block);
        return true;
    }
}
