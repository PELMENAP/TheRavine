# Biosphere specification

This document is normative for every mechanic that touches life in the world. It lists the biological principles the project is built on, the levels of organisation of its biosphere and the systems that implement each level.
The binding layer above it is [PHILOSOPHY.md](../PHILOSOPHY.md). Code maps: [docs/map](map/README.md). Hot-path rules: [OPTIMIZATION.md](OPTIMIZATION.md).

Two frames are used:
- **V. I. Vernadsky's doctrine of the biosphere**: the biosphere is the envelope of the planet where living matter is a geological force. It moves atoms and energy through biogeochemical cycles and shapes its own environment.
- **Systems biology**: life is a hierarchy of networks. Each level has its own state, its own dynamics and its own feedbacks, and the properties of a level emerge from interactions at the level below.

## 1. Principles

Every principle is a law of the world, so it holds for every creature, the player included (PHILOSOPHY.md, section 2). A new mechanic states which principles it touches and keeps them.

### 1.1 Conservation of energy and matter
- Energy is neither created nor destroyed inside the living part of the world: it enters as food growth, founder seeds and heat sources, flows between pools and leaves as losses.
- Every flow is booked in `EnergyLedger` (`Assets/Scripts/EntitySystem/AI/Colony/EnergyLedger.cs`). Tests check the ledger identity for agents (`EnergyLedger`) and for cells (`CellTests`).
- Birth, death, digestion and decay move energy between pools and never create it. A birth transfers energy from the parent (`BirthRule`, `ColonyPopulation.TryBirthTransfer`). A death returns the body to a corpse or to humus.
- Chemistry conserves every element: `ChemistryTable` rejects an unbalanced reaction (`docs/map/biosphere.md`).
- Outside `ChemistryTable`, organic matter and energy are tracked as one conserved currency in `EnergyLedger`; soil fertility is the mineral pool, and plant regrowth over it (`ChunkFoodIndex.GrowPlants`) is the external energy input that turns it into food; the season multiplies the growth rate (`foodGrowthWinter`..`foodGrowthSummer`, year mean of the two) and winter makes plants wilt (`winterWiltTau`). Wood is a second external input (`WoodIntake`); stone eaten by critters returns minerals to fertility.

### 1.2 Biogenic migration of atoms (Vernadsky's first biogeochemical principle)
- Matter circulates. Plants grow from soil fertility. Creatures eat plants, meat and fruit. Digestion losses, deaths and spoiled corpses return to humus (`ChunkFoodIndex.ReturnToSoil`), and humus feeds growth and cells again (`DrawSoil`).
- A new organism or structure joins this cycle: it takes from a pool that exists and returns to one. It never draws from nothing and never ends in a sink with no exit, except the booked losses of the ledger.

### 1.3 Living matter shapes its environment
Creatures change the medium they live in, and the change feeds back on them:
- treading compacts the soil and lowers fertility and ground speed (`docs/map/soil.md`);
- nests write chemical-like fields (food, danger, trail, territory) that guide others (`NestState`);
- warmth is emitted and drawn (`WarmthField`);
- cells write morphogens and substances into the chemistry field;
- colonies change the rules of the world through laws (`docs/map/codex.md`).

### 1.4 Heredity, variation and selection
- Every creature carries a genome, `GeneticParameters` (`Assets/Scripts/EntitySystem/AI/GeneticParameters.cs`): physiology, instincts, learning parameters, skill and caste predispositions.
  - Each gene has a range and a mutation scale, and the mutation chance is itself a gene.
- Reproduction is clonal with mutation, or sexual:
  - the partner is chosen by a tournament over fitness among consenting candidates (`EvolutionService.TournamentPick`, `CreatureCore.AcceptsMate`);
  - uniform crossover takes each gene from either parent with equal chance and averages the predisposition genes (`GeneticParameters.Crossover`);
  - linked crossover inherits genes in seven linkage groups, switching the source parent between neighbouring genes of a group at a rate set by the evolvable gene `RecombinationRate` (`GeneticParameters.LinkedCrossover`);
  - the mode is a law of the colony that receives the child (`ColonyState.Crossover`, drawn at creation with `linkedCrossoverFraction`), and applies to every parent of that colony, the player body included.
- Reproductive isolation emerges: 32 compatibility loci (`MateLoci`) give Dobzhansky–Muller conflicts that make hybrids of diverged lines inviable.
- Cell genomes drift by mutation at division. The species tag is inherited and never read to choose behaviour.
- Nothing is selected by a script. Fitness is measured from outcomes (food, reproduction, damage, survival), and selection acts through survival and mate choice.

### 1.5 Homeostasis and allostasis
- An organism keeps its internal state in bounds through feedback:
  - stomach and energy reserves (`DigestionComponent`);
  - health and rest healing;
  - the hormone-like states cortisol, oxytocin and ghrelin (`EntityModel.Homeostasis.cs`), which set exploration temperature and drives;
  - instinct latches with hysteresis (`InstinctSystem`).
- Stress is the allostatic load (`docs/map/ai-skills-stress.md`). It has sources, contagion, social relief and bounded consequences, and is neutral at zero.

### 1.6 Finitude and turnover
- Every living thing dies: of hunger, age (`MaxAgeMul`), virus, toxins, fire, wind, lightning or violence (`DeathCause`). No creature is exempt, the player included.
- Death frees matter and niches, and generations test inherited knowledge (PHILOSOPHY.md, section 8).
- Order has an upkeep: compaction relaxes, plants wilt in winter, fields and memories decay, unused skills decay, laws decay without support.

### 1.7 Host–parasite coevolution
- Viruses are genomes on a codon tape that a ribosome translates into effects on the host (`docs/map/virology.md`). They spread by contact, bite, gift and food, and they mutate and recombine.
- Hosts pay for immunity through a gene (`ImmuneInvestment`, `CreatureCore.ImmuneUpkeepMul`) and fight back with fever and excision.
- Endogenous segments and cytoplasmic incompatibility act back on reproduction (`BirthRule`).
- The arms race is not scripted: virulence and resistance follow from transmission and cost.

### 1.8 Development and self-organisation
- Cell type is not a label. It is recomputed every tick from local morphogen state (Turing-type reaction and diffusion, `ChemistryField`, `CellProgram`).
- Colony structure emerges from local rules:
  - castes come from response thresholds (`CasteThresholdSystem`);
  - nest sites from a quorum (`docs/map/ai-colony.md`);
  - flocks from boid rules;
  - roles from learning in a shared brain.

### 1.9 Learning and culture as a second inheritance
- Within a life, a creature learns by reinforcement in its colony's brain and grows a skill graph by use.
- Between creatures, knowledge passes through speech, whose meaning is inferred from use (`SpeechMetrics`), and through teaching of predictive expressions (`KnowledgeSystem`).
- Between bodies, skills pass in part to an heir (`SkillInheritance`).
- Genetic and cultural inheritance are separate channels. Saved brains do not hold genes.

### 1.10 Equality of law, inequality of endowment
- Every rule of the biosphere applies to every body by the same formula (PHILOSOPHY.md, section 2). The player treads, ages, falls ill, breeds through `IBreeder` and dies by the same code paths as creatures.
- Innate and earned differences are kept and never levelled. Earned skills reach the policy as input, so the shared brain can use them (`InputVectorizer.SkillOffset`).

### 1.11 Rules are data
- Every biological constant lives in `SimulationRules` or a ScriptableObject: rates, ranges, thresholds, species and reaction tables. Laws (`docs/map/codex.md`) and experiment variants change them at runtime.
- A species, substance, reaction or cell type is a row of data, not a branch in code.

## 2. Levels of the biosphere

### 2.1 Vernadsky's matter categories

| Category | Meaning | In the world |
|---|---|---|
| Living matter | The sum of living organisms | Agents (`EntityModel`), predators, the player body, biosphere cells; ambient layers (`birds`, `mobs`) |
| Biogenic matter | Made by life and no longer alive | Corpses, carried and stored food, fruit of cells, nest storage |
| Bio-inert matter | Made jointly by life and inert processes | Soil humus and compaction (`docs/map/soil.md`), chemistry field substances |
| Inert matter | Formed without life | Terrain, rock, water, landforms (`docs/map/landforms.md`, `docs/map/ravine.md`) |
| Energy inflow | The external driver of the cycles | Plant regrowth over soil fertility (`ChunkFoodIndex.GrowPlants`), limited by winter wilt (`SeasonClock`), founder seeds, heat and fuel, lightning (`docs/map/map-events.md`) |

Note: `birds` and `mobs` are currently ambient layers outside `EnergyLedger` and the trophic web below until migrated to the full lifecycle.

### 2.2 Functions of living matter (Vernadsky)

| Function | Meaning | Implementation |
|---|---|---|
| Energetic | Capture and transfer of energy along food chains | Plant growth, eating, digestion, predation, `EnergyLedger` flows |
| Concentrating | Accumulation of elements and energy in bodies and stores | Body energy, stomach, nest storage, carrying, cell content |
| Destructive | Breakdown of dead matter back to the medium | Corpse spoilage, `ReturnToSoil`, cell apoptosis, digestion loss |
| Environment-forming | Change of the medium by life | Compaction, humus, nest fields, warmth, morphogens, laws |
| Transport | Movement of matter by organisms | Carrying food to the nest, migration, corpses dropped where a body dies, critter dung, cell seeds carried in a gut of critter or agent, viral payloads in food, strains in critters and their corpses, nest storage raided by outsiders, grazed cell energy and toxin |
| Gas and redox | Exchange with the atmosphere and chemical transformation | Reactions inside cells and in the chemistry field (`ChemistryMath`) |

### 2.3 Hierarchy of organisation (systems biology)

| Level | State | Dynamics | Systems |
|---|---|---|---|
| Chemical | Substance and morphogen concentrations | Reaction, diffusion, exchange | `ChemistryField`, `ChemistryJobs`, `ChemistryTable` |
| Genetic | Genomes, compatibility loci, viral tapes | Mutation, crossover, recombination, translation | `GeneticParameters`, `MateLoci`, `CellGene`, `Tape`, `Ribosome` |
| Cellular | Cell content, energy, type | Sense, genome program, divide, die | `CellTickJob`, `CellProgram`, `CellReseeder` |
| Organism | Vitals, stomach, hormones, stress, skills, brain context | Metabolism, homeostasis, instincts, learning, ageing | `EntityModel`, `CreatureCore`, `InstinctSystem`, `SkillGraphStore` |
| Population | Lineages, fitness distribution, allele frequencies | Birth, death, mate choice, reseeding | `ColonyPopulation`, `EvolutionService`, `LineageStore` |
| Society (colony) | Castes, nest fields, storage, shared brain, speech | Division of labour, quorum, stigmergy, culture | `ColonyState`, `NestState`, `CasteThresholdSystem`, `SharedHierarchicalBrain`, `SpeechBus`, `KnowledgeSystem` |
| Community (ecosystem) | Food web: plants, cells, colonies, predators, viruses | Predation, competition, infection, decomposition | `ChunkFoodIndex`, `ColonyFood`, predator packs, `InfectionService`, `BiosphereSystem` |
| Biosphere | World ledger, soil, climate, laws | Cycles of energy and matter, seasons, disturbance, law-making | `EnergyLedger`, soil, `GlobalMapEvents`, `WorldCodexService` |

### 2.4 Trophic structure

| Level | Members | Eats | Is eaten by |
|---|---|---|---|
| Producers | Plant food (`FoodKind.Plant`, regrowth from fertility), biosphere cells (soil energy) | Soil fertility and humus | Agents, the player |
| Primary consumers | Agents with low `DietCarnivory`, the player | Plants, fruit of cells | Predators, agents with high carnivory |
| Secondary consumers | Predator packs, carnivorous agents | Meat, corpses | Each other |
| Parasites | Viral strains | Host energy and reproduction | Host immunity |
| Decomposers | Spoilage and soil return (a process, not organisms) | Corpses, digestion loss | — |

Diet is a gene (`DietCarnivory`), so the place of a creature in the web is inherited and selected, not assigned.

Because digestion and metabolic upkeep lose energy at every step, biomass and headcount naturally form an ecological pyramid: dense lower tiers (10⁴–10⁵ cells and producers) support progressively smaller populations of complex consumers and predators (10² agents). This aligns trophic structure with the simulation budgets in [OPTIMIZATION.md](OPTIMIZATION.md).

## 3. Requirements for a new mechanic

A mechanic that adds or changes life in the world:
1. Names the level of section 2.3 it lives on and the functions of section 2.2 it performs.
2. Books every energy change in `EnergyLedger` and adds a ledger-identity test.
3. Takes matter from an existing pool and returns it to one (section 1.2).
4. Has a cost of upkeep and a way to die or decay (section 1.6).
5. Keeps heritable parameters in a genome with ranges and mutation, and species as data (sections 1.4 and 1.11).
6. Applies by the same formula to the player and to every creature at that level, and by one shared rule whenever levels interact (section 1.10).
7. Leaves behaviour to emerge from genes, learning and local interaction, with no scripted roles (section 1.8).
8. Follows [OPTIMIZATION.md](OPTIMIZATION.md): scale of life comes before detail (PHILOSOPHY.md, section 6).
