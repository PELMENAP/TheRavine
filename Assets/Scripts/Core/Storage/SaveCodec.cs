using System;
using System.Collections.Generic;

namespace TheRavine.Base
{
    // Closed root set for IL2CPP. The same ordered schema drives reading and writing.
    public static class SaveCodec
    {
        public static byte[] Serialize<T>(T value)
        {
            using var io = new SaveArchive(Root<T>(), null);
            Transfer(io, value);
            return io.Finish();
        }

        public static T Deserialize<T>(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            using var io = new SaveArchive(Root<T>(), bytes);
            object result = Transfer<T>(io, default);
            io.Finish();
            return (T)result;
        }

        private static SaveArchive.Kind Root<T>()
        {
            if (typeof(T) == typeof(GlobalSettings)) return SaveArchive.Kind.Settings;
            if (typeof(T) == typeof(WorldConfiguration)) return SaveArchive.Kind.Config;
            if (typeof(T) == typeof(WorldState)) return SaveArchive.Kind.World;
            if (typeof(T) == typeof(SerializableInventorySlot)) return SaveArchive.Kind.Slot;
            if (typeof(T) == typeof(string)) return SaveArchive.Kind.Text;
            if (typeof(T) == typeof(List<string>)) return SaveArchive.Kind.Strings;
            throw new NotSupportedException($"No binary schema for {typeof(T)}");
        }

        private static object Transfer<T>(SaveArchive io, T input)
        {
            object data = input;
            switch (Root<T>())
            {
                case SaveArchive.Kind.Settings:
                    var settings = (GlobalSettings)data;
                    Field(io, ref settings);
                    return settings;
                case SaveArchive.Kind.Config:
                    var config = (WorldConfiguration)data;
                    Field(io, ref config);
                    return config;
                case SaveArchive.Kind.World:
                    var world = (WorldState)data;
                    Field(io, ref world);
                    return world;
                case SaveArchive.Kind.Slot:
                    var slot = (SerializableInventorySlot)data;
                    Field(io, ref slot);
                    return slot;
                case SaveArchive.Kind.Text:
                    var text = (string)data;
                    io.Field(ref text);
                    return text;
                case SaveArchive.Kind.Strings:
                    var list = (List<string>)data;
                    int count = io.Count(list?.Count ?? -1, 65536, sizeof(int));
                    if (count < 0) return null;
                    if (io.Reading) list = new List<string>(count);
                    for (int i = 0; i < count; i++)
                    {
                        string entry = io.Reading ? null : list[i];
                        io.Field(ref entry);
                        if (io.Reading) list.Add(entry);
                    }
                    return list;
                default: throw new NotSupportedException();
            }
        }

        private static void Field(SaveArchive io, ref WorldState.Vec3 v)
        {
            io.Field(ref v.x);
            io.Field(ref v.y);
            io.Field(ref v.z);
        }

        private static void Field(SaveArchive io, ref GlobalSettings v)
        {
            int n = io.Members(v == null, 21);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new GlobalSettings();
            if (n >= 1) io.Field(ref v.qualityLevel);
            if (n >= 2) io.Field(ref v.enableShadows);
            if (n >= 3) io.Field(ref v.enableParticles);
            if (n >= 4) io.Field(ref v.enableProfiling);
            if (n >= 5)
            {
                int raw = (int)v.controlType;
                io.Field(ref raw);
                if (io.Reading) v.controlType = (ControlType)raw;
            }
            if (n >= 6) io.Field(ref v.enableGrass);
            if (n >= 7) io.Field(ref v.enableGrassShadows);
            if (n >= 8) io.Field(ref v.grassDensityFactor);
            if (n >= 9) io.Field(ref v.fullscreen);
            if (n >= 10) io.Field(ref v.resolutionWidth);
            if (n >= 11) io.Field(ref v.resolutionHeight);
            if (n >= 12) io.Field(ref v.vSync);
            if (n >= 13) io.Field(ref v.targetFps);
            if (n >= 14) io.Field(ref v.masterVolume);
            if (n >= 15) io.Field(ref v.musicVolume);
            if (n >= 16) io.Field(ref v.sfxVolume);
            if (n >= 17) io.Field(ref v.graphicsVersion);
            if (n >= 18)
            {
                int raw = (int)v.scale;
                io.Field(ref raw);
                if (io.Reading) v.scale = (ScaleChoice)raw;
            }
            if (n >= 19)
            {
                int raw = (int)v.tone;
                io.Field(ref raw);
                if (io.Reading) v.tone = (ToneChoice)raw;
            }
            if (n >= 20)
            {
                int raw = (int)v.ambient;
                io.Field(ref raw);
                if (io.Reading) v.ambient = (AmbientChoice)raw;
            }
            if (n >= 21) io.Field(ref v.language);
        }

        private static void Field(SaveArchive io, ref WorldConfiguration v)
        {
            int n = io.Members(v == null, 24, 23);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new WorldConfiguration
            {
                startingSettlements = -1, generateStructures = false, generateRivers = false, featureEconomy = false, featureKnowledge = false, featureFission = false, featureMateLoci = false,
                featureStressSources = false, featureSocialRelief = false, featureStressContagion = false,
                featurePlayerStress = false, featureShelters = false, featureBuildings = false,
                featureTransplantTrainGuests = false, featurePeriodicGenotype = false,
                createdTime = 0, lastModifiedTime = 0
            };
            if (n >= 1) io.Field(ref v.worldName);
            if (n >= 2) io.Field(ref v.autosaveInterval);
            if (n >= 3) io.Field(ref v.timeScale);
            if (n >= 4) io.Field(ref v.maxEntityCount);
            if (n >= 5) io.Field(ref v.maxParticleCount);
            if (n >= 6) io.Field(ref v.generateStructures);
            if (n >= 7) io.Field(ref v.generateRivers);
            if (n >= 8) io.Field(ref v.featureKnowledge);
            if (n >= 9) io.Field(ref v.featureFission);
            if (n >= 10) io.Field(ref v.featureMateLoci);
            if (n >= 11) io.Field(ref v.featureStressSources);
            if (n >= 12) io.Field(ref v.featureSocialRelief);
            if (n >= 13) io.Field(ref v.featureStressContagion);
            if (n >= 14) io.Field(ref v.featurePlayerStress);
            if (n >= 15) io.Field(ref v.featureShelters);
            if (n >= 16) io.Field(ref v.featureBuildings);
            if (n >= 17) io.Field(ref v.featureTransplantTrainGuests);
            if (n >= 18) io.Field(ref v.featurePeriodicGenotype);
            if (n >= 19)
            {
                int raw = (int)v.difficulty;
                io.Field(ref raw);
                if (io.Reading) v.difficulty = (DifficultyLevel)raw;
            }
            if (n >= 20) io.Field(ref v.createdTime);
            if (n >= 21) io.Field(ref v.lastModifiedTime);
            if (n >= 22) io.Field(ref v.version);
            if (n >= 23) io.Field(ref v.featureEconomy);
            if (n >= 24) io.Field(ref v.startingSettlements);
        }

        private static void Field(SaveArchive io, ref SerializableInventorySlot v)
        {
            int n = io.Members(v == null, 6);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new SerializableInventorySlot();
            if (n >= 1) io.Field(ref v.title);
            if (n >= 2) io.Field(ref v.amount);
            if (n >= 3) io.Field(ref v.isEmpty);
            if (n >= 4) io.Field(ref v.maxStack);
            if (n >= 5) io.Field(ref v.flaw);
            if (n >= 6) io.Field(ref v.defect);
        }

        private static void Field(SaveArchive io, ref WorldState v)
        {
            int n = io.Members(v == null, 20, 19, 18);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new WorldState();
            if (n >= 1) io.Field(ref v.seed);
            if (n >= 2) io.Field(ref v.currency);
            if (n >= 3) Field(io, ref v.playerPosition);
            if (n >= 4) io.Field(ref v.cycleCount);
            if (n >= 5) io.Field(ref v.startTime);
            if (n >= 6) io.Field(ref v.gameWon);
            if (n >= 7) io.Field(ref v.lastSaveTime);
            if (n >= 8) Field(io, ref v.inventory);
            if (n >= 9) Field(io, ref v.rulesMultipliers);
            if (n >= 10) Field(io, ref v.playerSkills);
            if (n >= 11) Field(io, ref v.codex);
            if (n >= 12) io.Field(ref v.starterKitIssued);
            if (n >= 13) io.Field(ref v.worldIdentity);
            if (n >= 14) io.Field(ref v.legacyProfileWorldId);
            if (n >= 15) Field(io, ref v.economy);
            if (n >= 16) io.Field(ref v.lineGeneration);
            if (n >= 17) io.Field(ref v.lineRecipes);
            if (n >= 18) io.Field(ref v.entropy);
            if (n >= 19) Field(io, ref v.transit);
            if (n >= 20) io.Field(ref v.populationDigest);
        }

        private static void Field(SaveArchive io, ref TransitStopSave v)
        {
            int n = io.Members(v == null, 5);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new TransitStopSave();
            if (n >= 1) io.Field(ref v.colonyId);
            if (n >= 2) io.Field(ref v.x);
            if (n >= 3) io.Field(ref v.y);
            if (n >= 4) io.Field(ref v.z);
            if (n >= 5) io.Field(ref v.loopOrder);
        }

        private static void Field(SaveArchive io, ref TransitCarriageSave v)
        {
            int n = io.Members(v == null, 6);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new TransitCarriageSave();
            if (n >= 1) io.Field(ref v.id);
            if (n >= 2) io.Field(ref v.arcDistance);
            if (n >= 3) io.Field(ref v.dwellLeft);
            if (n >= 4)
            {
                byte dir = unchecked((byte)v.direction);
                io.Field(ref dir);
                if (io.Reading) v.direction = unchecked((sbyte)dir);
            }
            if (n >= 5) io.Field(ref v.passengerCount);
            if (n >= 6) io.Field(ref v.cargoCount);
        }

        private static void Field(SaveArchive io, ref TransitSave v)
        {
            int n = io.Members(v == null, 5);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new TransitSave();
            if (n >= 1) io.Field(ref v.version);
            if (n >= 2) io.Field(ref v.seeded);
            if (n >= 3) Field(io, ref v.stops);
            if (n >= 4) Field(io, ref v.carriages);
            if (n >= 5) io.Field(ref v.nextId);
        }

        private static void Field(SaveArchive io, ref TransitStopSave[] values)
        {
            int n = io.Count(values?.Length ?? -1, 1024, 1);
            if (io.Reading) values = n < 0 ? null : new TransitStopSave[n];
            for (int i = 0; i < n; i++) Field(io, ref values[i]);
        }

        private static void Field(SaveArchive io, ref TransitCarriageSave[] values)
        {
            int n = io.Count(values?.Length ?? -1, 1024, 1);
            if (io.Reading) values = n < 0 ? null : new TransitCarriageSave[n];
            for (int i = 0; i < n; i++) Field(io, ref values[i]);
        }

        private static void Field(SaveArchive io, ref CodexSave v)
        {
            int n = io.Members(v == null, 17);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new CodexSave();
            if (n >= 1) io.Field(ref v.version);
            if (n >= 2) io.Field(ref v.axisCount);
            if (n >= 3) io.Field(ref v.nextLawId);
            if (n >= 4) Field(io, ref v.lawIds);
            if (n >= 5) Field(io, ref v.lawAuthors);
            if (n >= 6) Field(io, ref v.lawSupports);
            if (n >= 7) Field(io, ref v.lawCreated);
            if (n >= 8) Field(io, ref v.lawDeltas);
            if (n >= 9) Field(io, ref v.opposition);
            if (n >= 10) Field(io, ref v.priceWeights);
            if (n >= 11) Field(io, ref v.priceCovariance);
            if (n >= 12) Field(io, ref v.priceMeanTheta);
            if (n >= 13) io.Field(ref v.priceMeanFlux);
            if (n >= 14) io.Field(ref v.priceSamples);
            if (n >= 15) Field(io, ref v.stakeAuthors);
            if (n >= 16) Field(io, ref v.stakePushes);
            if (n >= 17) Field(io, ref v.stakeEnergies);
        }

        private static void Field(SaveArchive io, ref PlayerSkillSave v)
        {
            int n = io.Members(v == null, 13, 12);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new PlayerSkillSave();
            if (n >= 1) io.Field(ref v.skillCount);
            if (n >= 2) Field(io, ref v.genes);
            if (n >= 3) Field(io, ref v.forest);
            if (n >= 4) Field(io, ref v.levels);
            if (n >= 5) Field(io, ref v.peaks);
            if (n >= 6) Field(io, ref v.active);
            if (n >= 7) io.Field(ref v.islandMask);
            if (n >= 8) io.Field(ref v.prunedMask);
            if (n >= 9) Field(io, ref v.bridges);
            if (n >= 10) io.Field(ref v.phiPeak);
            if (n >= 11) io.Field(ref v.spentEdgePoints);
            if (n >= 12) io.Field(ref v.autoMode);
            if (n >= 13) io.Field(ref v.xpPool);
        }

        private static void Field(SaveArchive io, ref EconomyTrust v)
        {
            int n = io.Members(v == null, 3);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new EconomyTrust();
            if (n >= 1) io.Field(ref v.account);
            if (n >= 2) io.Field(ref v.key);
            if (n >= 3) io.Field(ref v.value);
        }

        private static void Field(SaveArchive io, ref EconomyLoan v)
        {
            int n = io.Members(v == null, 14);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new EconomyLoan();
            if (n >= 1) io.Field(ref v.borrower);
            if (n >= 2) io.Field(ref v.lender);
            if (n >= 3) io.Field(ref v.lenderKey);
            if (n >= 4) io.Field(ref v.owed);
            if (n >= 5) io.Field(ref v.second);
            if (n >= 6) io.Field(ref v.held);
            if (n >= 7) io.Field(ref v.floor);
            if (n >= 8) io.Field(ref v.age);
            if (n >= 9) io.Field(ref v.rate);
            if (n >= 10) io.Field(ref v.baseMembers);
            if (n >= 11) io.Field(ref v.baseCells);
            if (n >= 12) io.Field(ref v.secondDecided);
            if (n >= 13) io.Field(ref v.defaulted);
            if (n >= 14) io.Field(ref v.settled);
        }

        private static void Field(SaveArchive io, ref EconomyCredit v)
        {
            int n = io.Members(v == null, 5);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new EconomyCredit();
            if (n >= 1) io.Field(ref v.colony);
            if (n >= 2) io.Field(ref v.age);
            if (n >= 3) io.Field(ref v.taken);
            if (n >= 4) io.Field(ref v.repaid);
            if (n >= 5) io.Field(ref v.defaulted);
        }

        private static void Field(SaveArchive io, ref EconomyCaravan v)
        {
            int n = io.Members(v == null, 21, 17);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new EconomyCaravan();
            if (n >= 1) io.Field(ref v.buyer);
            if (n >= 2) io.Field(ref v.seller);
            if (n >= 3) io.Field(ref v.payer);
            if (n >= 4) io.Field(ref v.kind);
            if (n >= 5) io.Field(ref v.sent);
            if (n >= 6) io.Field(ref v.cargo);
            if (n >= 7) io.Field(ref v.price);
            if (n >= 8) io.Field(ref v.x);
            if (n >= 9) io.Field(ref v.z);
            if (n >= 10) io.Field(ref v.returning);
            if (n >= 11) io.Field(ref v.buyerGone);
            if (n >= 12) io.Field(ref v.sellerGone);
            if (n >= 13) io.Field(ref v.progress);
            if (n >= 14) io.Field(ref v.fund);
            if (n >= 15) io.Field(ref v.raised);
            if (n >= 16) Field(io, ref v.backers);
            if (n >= 17) Field(io, ref v.shares);
            if (n >= 18) io.Field(ref v.transitPhase);
            if (n >= 19) io.Field(ref v.transitCarriageId);
            if (n >= 20) io.Field(ref v.originStop);
            if (n >= 21) io.Field(ref v.targetStop);
        }

        private static void Field(SaveArchive io, ref EconomySave v)
        {
            int n = io.Members(v == null, 30, 28);
            if (n < 0) { v = null; return; }
            if (io.Reading) v = new EconomySave();
            if (n >= 1) io.Field(ref v.version);
            if (n >= 2) io.Field(ref v.vault);
            if (n >= 3) Field(io, ref v.colonyIds);
            if (n >= 4) Field(io, ref v.treasuries);
            if (n >= 5) Field(io, ref v.stone);
            if (n >= 6) io.Field(ref v.decayRound);
            if (n >= 7) io.Field(ref v.hostDecayRound);
            if (n >= 8) io.Field(ref v.decayElapsed);
            if (n >= 9) Field(io, ref v.vaultGoods);
            if (n >= 10) Field(io, ref v.vaultCounts);
            if (n >= 11) Field(io, ref v.hostGoods);
            if (n >= 12) Field(io, ref v.hostCounts);
            if (n >= 13) Field(io, ref v.censusGoods);
            if (n >= 14) Field(io, ref v.censusAverages);
            if (n >= 15) Field(io, ref v.tradeReserve);
            if (n >= 16) Field(io, ref v.tradeTolerance);
            if (n >= 17) Field(io, ref v.storageOwed);
            if (n >= 18) Field(io, ref v.creatureIds);
            if (n >= 19) Field(io, ref v.creatureMoney);
            if (n >= 20) Field(io, ref v.lessonTeachers);
            if (n >= 21) Field(io, ref v.lessonCounts);
            if (n >= 22) Field(io, ref v.trust);
            if (n >= 23) Field(io, ref v.caravans);
            if (n >= 24) Field(io, ref v.tradeLend);
            if (n >= 25) Field(io, ref v.loans);
            if (n >= 26) Field(io, ref v.credit);
            if (n >= 27) Field(io, ref v.shadowGoods);
            if (n >= 28) Field(io, ref v.shadowCounts);
            if (n >= 29) Field(io, ref v.prices);
            if (n >= 30) Field(io, ref v.activity);
        }

        private static void Field(SaveArchive io, ref EconomyCaravan[] values)
        {
            int n = io.Count(values?.Length ?? -1, 65536, 1);
            if (io.Reading) values = n < 0 ? null : new EconomyCaravan[n];
            for (int i = 0; i < n; i++) Field(io, ref values[i]);
        }

        private static void Field(SaveArchive io, ref EconomyCredit[] values)
        {
            int n = io.Count(values?.Length ?? -1, 65536, 1);
            if (io.Reading) values = n < 0 ? null : new EconomyCredit[n];
            for (int i = 0; i < n; i++) Field(io, ref values[i]);
        }

        private static void Field(SaveArchive io, ref EconomyLoan[] values)
        {
            int n = io.Count(values?.Length ?? -1, 65536, 1);
            if (io.Reading) values = n < 0 ? null : new EconomyLoan[n];
            for (int i = 0; i < n; i++) Field(io, ref values[i]);
        }

        private static void Field(SaveArchive io, ref EconomyTrust[] values)
        {
            int n = io.Count(values?.Length ?? -1, 65536, 1);
            if (io.Reading) values = n < 0 ? null : new EconomyTrust[n];
            for (int i = 0; i < n; i++) Field(io, ref values[i]);
        }

        private static void Field(SaveArchive io, ref SerializableInventorySlot[] values)
        {
            int n = io.Count(values?.Length ?? -1, 4096, 1);
            if (io.Reading) values = n < 0 ? null : new SerializableInventorySlot[n];
            for (int i = 0; i < n; i++) Field(io, ref values[i]);
        }

        private static void Field(SaveArchive io, ref float[] values)
        {
            int n = io.Count(values?.Length ?? -1, 1 << 20, sizeof(float));
            if (io.Reading) values = n < 0 ? null : new float[n];
            for (int i = 0; i < n; i++) io.Field(ref values[i]);
        }

        private static void Field(SaveArchive io, ref int[] values)
        {
            int n = io.Count(values?.Length ?? -1, 1 << 20, sizeof(int));
            if (io.Reading) values = n < 0 ? null : new int[n];
            for (int i = 0; i < n; i++) io.Field(ref values[i]);
        }

        private static void Field(SaveArchive io, ref long[] values)
        {
            int n = io.Count(values?.Length ?? -1, 1 << 20, sizeof(long));
            if (io.Reading) values = n < 0 ? null : new long[n];
            for (int i = 0; i < n; i++) io.Field(ref values[i]);
        }

        private static void Field(SaveArchive io, ref ulong[] values)
        {
            int n = io.Count(values?.Length ?? -1, 1 << 20, sizeof(ulong));
            if (io.Reading) values = n < 0 ? null : new ulong[n];
            for (int i = 0; i < n; i++) io.Field(ref values[i]);
        }

        private static void Field(SaveArchive io, ref ushort[] values)
        {
            int n = io.Count(values?.Length ?? -1, 1 << 20, sizeof(ushort));
            if (io.Reading) values = n < 0 ? null : new ushort[n];
            for (int i = 0; i < n; i++) io.Field(ref values[i]);
        }
    }
}
