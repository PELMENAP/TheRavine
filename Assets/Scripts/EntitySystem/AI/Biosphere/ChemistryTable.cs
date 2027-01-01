using System;
using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public struct ReactionDef
    {
        public int4  ReactantSubstance;
        public int4  ReactantCount;
        public int4  ProductSubstance;
        public int4  ProductCount;
        public float Rate;
        public float CellRate;
        public float EnergyYield;
        public byte Reactants;
        public byte Terms;
    }

    public struct CellTypeDef
    {
        public float UptakeMul;
        public float DrainMul;
        public float FruitEnergy;
        public float FruitInterval;
        public float BondPull;
    }

    public struct CellSpeciesDef
    {
        public float FruitPoolThreshold;
        public float MinMoisture;
        public float MinSeason;
        public float MinHumus;
        public float HumusStarveDrain;
        public float CompactionDrain;
        public float FireDrain;
        public byte  MinBondsForFruit;
        public byte  WebVisual;
    }

    public struct ChemistryView
    {
        [Unity.Collections.ReadOnly] public NativeArray<ReactionDef> Reactions;
        [Unity.Collections.ReadOnly] public NativeArray<ReactionDef> Environmental;
        [Unity.Collections.ReadOnly] public NativeArray<ReactionDef> Intracellular;
        [Unity.Collections.ReadOnly] public NativeArray<int4>        Composition;
        [Unity.Collections.ReadOnly] public NativeArray<float>       Diffusion;
        [Unity.Collections.ReadOnly] public NativeArray<float>       Reference;
        [Unity.Collections.ReadOnly] public NativeArray<float>       Exchange;
        [Unity.Collections.ReadOnly] public NativeArray<float>       Decay;
        [Unity.Collections.ReadOnly] public NativeArray<float>       Toxicity;
        [Unity.Collections.ReadOnly] public NativeArray<CellTypeDef> Types;
        [Unity.Collections.ReadOnly] public NativeArray<CellSpeciesDef> Species;
        public int Substances;
        public int Morphogens;
        public int Channels;
    }

    public sealed class ChemistryTable : IDisposable
    {
        public const int MaxSubstances = 8;
        public const int MaxElements   = 4;
        public const int MaxReactions  = 16;
        public const int MaxTerms      = 4;

        private NativeArray<ReactionDef> _reactions;
        private NativeArray<ReactionDef> _environmental;
        private NativeArray<ReactionDef> _intracellular;
        private NativeArray<int4>        _composition;
        private NativeArray<float>       _diffusion;
        private NativeArray<float>       _reference;
        private NativeArray<float>       _exchange;
        private NativeArray<float>       _decay;
        private NativeArray<float>       _toxicity;
        private NativeArray<CellTypeDef> _types;
        private NativeArray<CellSpeciesDef> _species;
        private int _substances;
        private int _morphogens;
        private int _rejected;

        public int Substances => _substances;
        public int Morphogens => _morphogens;
        public int Channels   => _substances + _morphogens;
        public int Rejected   => _rejected;
        public int TypeCount  => _types.IsCreated ? _types.Length : 0;

        public ChemistryView View => new ChemistryView
        {
            Reactions   = _reactions,
            Environmental = _environmental,
            Intracellular = _intracellular,
            Composition = _composition,
            Diffusion   = _diffusion,
            Reference   = _reference,
            Exchange    = _exchange,
            Decay       = _decay,
            Toxicity    = _toxicity,
            Types       = _types,
            Species     = _species,
            Substances  = _substances,
            Morphogens  = _morphogens,
            Channels    = Channels
        };

        public static ChemistryTable Build(SimulationRules rules)
        {
            var t = new ChemistryTable();
            t.Fill(rules);
            return t;
        }

        private void Fill(SimulationRules rules)
        {
            var substances = rules.BiosphereSubstances;
            var reactions  = rules.BiosphereReactions;
            var types      = rules.BiosphereCellTypes;

            _substances = math.clamp(substances.Length, 1, MaxSubstances);
            _morphogens = math.clamp(rules.BiosphereMorphogens, 0, CellProgram.MaxMorphogens);
            int channels = _substances + _morphogens;

            _composition = new NativeArray<int4>(_substances, Allocator.Persistent);
            _diffusion   = new NativeArray<float>(channels, Allocator.Persistent);
            _reference   = new NativeArray<float>(_substances, Allocator.Persistent);
            _exchange    = new NativeArray<float>(_substances, Allocator.Persistent);
            _decay       = new NativeArray<float>(math.max(_morphogens, 1), Allocator.Persistent);
            _toxicity    = new NativeArray<float>(_substances, Allocator.Persistent);

            for (int s = 0; s < _substances; s++)
            {
                var def = substances[s];
                _composition[s] = math.max(def.composition, int4.zero);
                _diffusion[s]   = math.max(def.diffusion, 0f);
                _reference[s]   = math.max(def.reference, 0f);
                _exchange[s]    = math.max(def.exchange, 0f);
                _toxicity[s]    = math.max(def.toxicity, 0f);
            }

            for (int m = 0; m < _morphogens; m++)
            {
                _diffusion[_substances + m] = math.max(rules.BiosphereMorphogenDiffusion(m), 0f);
                _decay[m] = math.max(rules.BiosphereMorphogenDecay(m), 0f);
            }

            int reactionCount = math.min(reactions.Length, MaxReactions);
            _rejected = 0;
            var compiled = new NativeArray<ReactionDef>(reactionCount, Allocator.Temp);
            try
            {
                int accepted = 0, environment = 0, cells = 0;
                for (int i = 0; i < reactionCount; i++)
                {
                    if (!TryCompile(reactions[i], out ReactionDef def))
                    {
                        _rejected++;
                        continue;
                    }
                    compiled[accepted++] = def;
                    if (def.Rate > 0f) environment++;
                    if (def.CellRate > 0f) cells++;
                }

                _reactions = new NativeArray<ReactionDef>(accepted, Allocator.Persistent);
                _environmental = new NativeArray<ReactionDef>(environment, Allocator.Persistent);
                _intracellular = new NativeArray<ReactionDef>(cells, Allocator.Persistent);
                environment = cells = 0;
                for (int i = 0; i < accepted; i++)
                {
                    ReactionDef def = compiled[i];
                    _reactions[i] = def;
                    if (def.Rate > 0f) _environmental[environment++] = def;
                    if (def.CellRate > 0f)
                    {
                        def.Rate = def.CellRate;
                        _intracellular[cells++] = def;
                    }
                }
            }
            finally
            {
                compiled.Dispose();
            }

            int typeCount = math.clamp(types.Length, 1, CellProgram.MaxTypes);
            _types = new NativeArray<CellTypeDef>(typeCount, Allocator.Persistent);
            for (int i = 0; i < typeCount; i++)
            {
                var d = types[i];
                _types[i] = new CellTypeDef
                {
                    UptakeMul     = math.max(d.uptakeMul, 0f),
                    DrainMul      = math.max(d.drainMul, 0f),
                    FruitEnergy   = math.max(d.fruitEnergy, 0f),
                    FruitInterval = math.max(d.fruitInterval, 0f),
                    BondPull      = d.bondPull > 0f ? d.bondPull : 1f
                };
            }

            var species = rules.BiosphereSpecies;
            int speciesCount = math.clamp(species.Length, 1, CellProgram.MaxSpecies);
            _species = new NativeArray<CellSpeciesDef>(speciesCount, Allocator.Persistent);
            for (int i = 0; i < speciesCount; i++)
            {
                var s = species[i];
                _species[i] = new CellSpeciesDef
                {
                    FruitPoolThreshold = math.max(s.fruitPoolThreshold, 0f),
                    MinMoisture        = math.saturate(s.minMoisture),
                    MinSeason          = math.clamp(s.minSeason, -1f, 1f),
                    MinHumus           = math.max(s.minHumus, 0f),
                    HumusStarveDrain   = math.max(s.humusStarveDrain, 0f),
                    CompactionDrain    = math.max(s.compactionDrain, 0f),
                    FireDrain          = math.max(s.fireDrain, 0f),
                    MinBondsForFruit   = (byte)math.clamp(s.minBondsForFruit, 0, 8),
                    WebVisual          = (byte)(s.myceliumWeb ? 1 : 0)
                };
            }
        }

        private bool TryCompile(SimulationRules.ReactionRule rule, out ReactionDef def)
        {
            def = default;
            if (rule.reactants == null || rule.products == null) return false;
            if (rule.reactants.Length == 0 || rule.reactants.Length > MaxTerms || rule.products.Length > MaxTerms) return false;

            var rs = new int4(-1); var rc = int4.zero;
            var ps = new int4(-1); var pc = int4.zero;
            var balance = int4.zero;

            for (int i = 0; i < rule.reactants.Length; i++)
            {
                var term = rule.reactants[i];
                if ((uint)term.substance >= (uint)_substances || term.count <= 0) return false;
                rs[i] = term.substance;
                rc[i] = term.count;
                balance -= _composition[term.substance] * term.count;
            }
            for (int i = 0; i < rule.products.Length; i++)
            {
                var term = rule.products[i];
                if ((uint)term.substance >= (uint)_substances || term.count <= 0) return false;
                ps[i] = term.substance;
                pc[i] = term.count;
                balance += _composition[term.substance] * term.count;
            }
            if (math.any(balance != int4.zero)) return false;

            def = new ReactionDef
            {
                ReactantSubstance = rs, ReactantCount = rc,
                ProductSubstance  = ps, ProductCount  = pc,
                Reactants   = (byte)rule.reactants.Length,
                Terms       = (byte)math.max(rule.reactants.Length, rule.products.Length),
                Rate        = math.max(rule.rate, 0f),
                CellRate    = math.max(rule.cellRate, 0f),
                EnergyYield = rule.energyYield
            };
            return true;
        }

        public void Dispose()
        {
            if (_environmental.IsCreated) _environmental.Dispose();
            if (_intracellular.IsCreated) _intracellular.Dispose();
            if (_reactions.IsCreated)   _reactions.Dispose();
            if (_composition.IsCreated) _composition.Dispose();
            if (_diffusion.IsCreated)   _diffusion.Dispose();
            if (_reference.IsCreated)   _reference.Dispose();
            if (_exchange.IsCreated)    _exchange.Dispose();
            if (_decay.IsCreated)       _decay.Dispose();
            if (_toxicity.IsCreated)    _toxicity.Dispose();
            if (_types.IsCreated)       _types.Dispose();
            if (_species.IsCreated)     _species.Dispose();
        }
    }
}
