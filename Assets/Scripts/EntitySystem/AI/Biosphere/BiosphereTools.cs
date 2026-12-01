using UnityEngine;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class BiosphereTools : MonoBehaviour
    {
        public int species;
        public int count = 12;
        public float radius = 8f;
        public float energy;

        private BiosphereSystem _system;

        public BiosphereSystem Source => _system;

        public static BiosphereTools Create(BiosphereSystem system)
        {
            var go = new GameObject("BiosphereTools") { hideFlags = HideFlags.DontSave };
            var tools = go.AddComponent<BiosphereTools>();
            tools._system = system;
            return tools;
        }

        private bool TryFocus(out Vector3 point)
        {
            point = default;
            Camera camera = Camera.main;
            if (camera == null)
            {
                Debug.LogWarning("[Biosphere] no main camera to take the view point from");
                return false;
            }

            Ray ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            point = Physics.Raycast(ray, out RaycastHit hit, 2000f) ? hit.point : camera.transform.position;
            return true;
        }

        [ContextMenu("Seed selected species at view")]
        public void SeedSelected()
        {
            if (_system == null || !TryFocus(out Vector3 at)) return;
            int queued = _system.SeedAround(at.x, at.z, species, count, radius, energy);
            Debug.Log($"[Biosphere] seeding {_system.SpeciesName(species)}: {queued} of {count} cells queued at ({at.x:F0}, {at.z:F0}); they appear on the next ecology tick");
        }

        [ContextMenu("Seed every species at view")]
        public void SeedEach()
        {
            if (_system == null || !TryFocus(out Vector3 at)) return;
            for (int k = 0; k < _system.SpeciesDefined; k++)
            {
                int queued = _system.SeedAround(at.x + (k - (_system.SpeciesDefined - 1) * 0.5f) * radius * 2.5f, at.z, k, count, radius, energy);
                Debug.Log($"[Biosphere] seeding {_system.SpeciesName(k)}: {queued} of {count} cells queued");
            }
        }

        [ContextMenu("Kill selected species")]
        public void KillSelected()
        {
            if (_system == null) return;
            _system.RequestKill(1u << species);
            Debug.Log($"[Biosphere] species {_system.SpeciesName(species)} will die out on the next ecology tick");
        }

        [ContextMenu("Kill all cells")]
        public void KillAll()
        {
            if (_system == null) return;
            _system.RequestKill(0xFFu);
            Debug.Log("[Biosphere] all cells will die out on the next ecology tick");
        }

        [ContextMenu("Force reseed now")]
        public void ForceReseed()
        {
            if (_system == null) return;
            _system.RequestReseedNow();
            Debug.Log("[Biosphere] every chunk will receive one reseeded cell on the next ecology tick");
        }

        [ContextMenu("Log stats")]
        public void LogStats()
        {
            if (_system == null) return;
            var text = new System.Text.StringBuilder(256);
            text.Append("[Biosphere] chunks ").Append(_system.ChunkCount).Append(", cells ").Append(_system.CellCount)
                .Append(", energy ").Append(_system.EnergyStock.ToString("F1")).Append(", divisions ").Append(_system.Divisions)
                .Append(", deaths ").Append(_system.Deaths).Append(", species ").Append(_system.SpeciesAlive).Append('/').Append(_system.SpeciesDefined);
            for (int k = 0; k < _system.SpeciesDefined; k++)
                text.Append("\n  ").Append(_system.SpeciesName(k)).Append(": ").Append(_system.SpeciesCells(k));
            Debug.Log(text.ToString());
        }
    }
}
