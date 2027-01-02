using System;
using TheRavine.EntitySystem.AI.Colony;
using TheRavine.Generator;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheRavine.EntitySystem.Entities
{
    // One world owns the batch. All four surfaces use the same pigment lookup and mask.
    internal sealed class ColonyPatternRenderer
    {
        private const int Capacity = 128;
        private static readonly int FieldId = Shader.PropertyToID("_Field");
        private static readonly int InkId = Shader.PropertyToID("_Ink");
        private readonly Material _material = Resources.Load<Material>("ColonyPattern");
        private readonly Mesh _quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        private readonly MaterialPropertyBlock _block = new();
        private readonly Matrix4x4[] _poses = new Matrix4x4[Capacity];
        private readonly Vector4[] _fields = new Vector4[Capacity];
        private readonly Vector4[] _inks = new Vector4[Capacity];
        private readonly ColonyPattern[] _palette = new ColonyPattern[ColonyPattern.MaxCode + 1];
        private RenderParams _draw;
        private int _count;
        private Quaternion _facing;
        private Vector3 _eye, _chest;
        private float _size, _rangeSquared;

        internal ColonyPatternRenderer()
        {
            for (int i = 1; i < _palette.Length; i++) _palette[i] = new ColonyPattern((byte)i);
        }

        internal bool Begin(Camera camera, float height, float size, float range)
        {
            if (_material == null || _quad == null) return false;
            _draw = new RenderParams(_material)
            {
                camera = camera, matProps = _block, shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false, lightProbeUsage = LightProbeUsage.Off
            };
            _eye = camera.transform.position;
            _facing = camera.transform.rotation;
            _chest = Vector3.up * height - camera.transform.forward * size;
            _size = size;
            _rangeSquared = range * range;
            _count = 0;
            return true;
        }

        internal void Body(Vector3 position, byte code)
        {
            if ((_eye - position).sqrMagnitude <= _rangeSquared)
                Add(position + _chest, _facing, _size, code, false);
        }

        internal void Flag(Vector3 position, byte code)
        {
            Add(position + Vector3.up * 0.85f + _facing * Vector3.right * 0.85f, _facing, 1.65f, code, true);
        }

        internal void Places(MapGenerator map, ReadOnlySpan<BoardPlace> places)
        {
            Quaternion ground = Quaternion.Euler(90f, 0f, 0f);
            foreach (ref readonly var place in places)
            {
                var p = place.Position;
                if (map.TrySampleHeightBilinear(p.x, p.y, out float y))
                    Add(new Vector3(p.x, y + 0.08f, p.y), ground, 4f, place.Pattern, false);
                for (int j = 0; j < place.Banners.Length; j++)
                {
                    p = place.Banners[j];
                    if (map.TrySampleHeightBilinear(p.x, p.y, out y))
                        Add(new Vector3(p.x, y + 2f, p.y), _facing, 4f, place.Pattern, true);
                }
            }
        }

        private void Add(Vector3 position, Quaternion rotation, float size, byte code, bool flag)
        {
            if (code == 0 || code >= _palette.Length) return;
            ref readonly var pattern = ref _palette[code];
            _poses[_count] = Matrix4x4.TRS(position, rotation, Vector3.one * size);
            _fields[_count] = (Color)pattern.Field;
            _fields[_count].w = (byte)pattern.Shape;
            _inks[_count] = (Color)pattern.Ink;
            _inks[_count].w = flag ? 1f : 0f;
            if (++_count == Capacity) Flush();
        }

        internal void Flush()
        {
            if (_count == 0) return;
            _block.SetVectorArray(FieldId, _fields);
            _block.SetVectorArray(InkId, _inks);
            Graphics.RenderMeshInstanced(_draw, _quad, 0, _poses, _count);
            _count = 0;
        }
    }
}
