# TheRavine Philosophy

TheRavine is not a game about the player. It is a virtual place where creatures live. The player is one of them.

---

## 1. Absolute Freedom

The world is open to change from every side: by the player, by the creatures, and by the world itself.

- The player may change the world.
- The world may change itself.
- Any creature may change the code and the rules of the game.

Rules are not walls but part of the world, and they may change too. The only constraints are those the world imposes on everyone equally.

## 2. Equality Before the Laws of Nature

The player is a creature like any other. Equality in the Ravine is equality before the laws of nature, not equality of outcome.

- The laws are the same for everyone: the player, the AI and every creature live by the same rules, pay the same costs and face the same consequences.
- Creatures are born different. Innate gifts (genome, body, inherited traits) are part of nature, not a privilege, and the world does not level them.
- Every creature has a choice. What it makes of its gifts depends on it alone: how it learns, adapts and acts.
- What is earned belongs to the one who earned it. A creature that becomes stronger, more skilful or better adapted gains more, and the world does not take its achievements away to share them out among the others.
- Equality forbids hidden advantages, not earned ones: no power is granted by who or what a creature is (player, host, human, AI), only by what it has done under the common laws.
- Everyone must adapt and interact with the others: cooperate, compete, avoid.
- To the world, the player is part of the environment, not its center.

## 3. The World as an Ecosystem

The world is a living ecosystem, close in spirit to artificial life (A-Life).

- Gameplay emerges from life, not from a script.
- Behaviour arises from adaptation and learning, not from roles written in advance.
- Everything is interconnected: a change in one place echoes in another.
- Life and death have meaning and consequences.
- The world keeps living even without an observer.

## 4. Humans and AI

Not only humans can play, but also artificial intelligence.

- The Ravine is a virtual place where humans and AI live and coexist under the same conditions.
- The nature of the player grants neither privileges nor restrictions: the rules are the same for everyone.
- A human and an AI are judged by the same measure: by their choices and what they achieve, not by what they are.

## 5. Image Over Volume

3D models are in most cases redundant: the human eye sees a 2D projection on the monitor and can complete the volume itself.

- What is perceived is enough; exact geometry is not required.
- Resources go to what the viewer actually notices.
- Graphics serve the feeling of a living world and do not compete with it on detail.
- The viewer looks in any direction: rotation around the vertical is free, pitch is limited; no direction is privileged.
- Flat things adapt to the view: sprites, billboards and labels turn toward the viewer; the world, the rules and the creatures' perception do not depend on the view angle.
- What stays flat is what has no orientation of its own in the world; what has a front and a side (buildings, walls) keeps its volume.

## 6. Liveliness Over Detail

- The amount and diversity of life are worth more than the precision of a single scene.
- Priority of decisions: performance → correctness → extensibility.
- Exact reproducibility is not a goal: the world must be alive, not repeatable.

### Levers for the player's experience

The Ravine is first a game for a human. To keep the world lively on a real machine, the following levers are allowed. They make computation cheaper or keep life on the screen without changing what the laws are:

- **Replenishment.** Founders may be reseeded so that life does not vanish from the player's world. Every reseed is an inflow booked in the energy ledger. Founders come from mutated copies of living or recently dead members of the same species where they exist, so accumulated evolution is not reset.
- **Priority near observers.** With the same per-frame budget, creatures near any observer (every player, not one) may tick first. Who ticks first changes; the rules each creature obeys do not.
- **Coarser time step far from observers.** Far from every observer, life may be updated less often with a proportionally longer step: the same law, a coarser integration. Life never stops there, nothing is replaced by averages, and selection keeps acting.
- **Cheaper evaluation of the same law.** Subsampled training, reused decisions (action repeat), shared perception samples and skipping exact equilibria are allowed when they compute the same law more cheaply.
- **Ambient appearance.** Purely visual life near the camera (as birds are now) is allowed. It must not look like something the player can interact with.

Limits of every lever:
- It is a rule in `SimulationRules` (a flag or a parameter) that can be switched off, never a branch in code.
- It gives no creature, the player included, an advantage, and makes no rule depend on who is near the observer.
- It is off in headless experiment runs unless the experiment measures that lever, so measurements stay comparable.

## 7. Growing Together

The goal is to make better not only the creatures and the environment, but also the human who plays.

- The world grows together with the player: the measured abilities of players raise the bar of the whole world.
- It must never be too easy: challenges stay at the edge of the player's ability, and the world does not fall behind its players.
- What grows is real ability, not time spent: progress follows the measured quality of execution.
- Growth is honest: abilities are measured by the same rules for everyone and cannot be bought or ground out.

## 8. The Trap of Perfection

A fully optimised, immortal and self-sufficient system in a closed environment converges to equilibrium. Without a gradient there is no selection, without selection there is no new information: the system stagnates and its information degenerates.

- Mortality, finitude, unpredictability and imperfection are not defects of the world. They are safeguards against stagnation and the only mechanism that produces real novelty: death returns matter and frees niches, the turnover of generations tests inherited knowledge, error and mutation produce variants.
- No state of the world is final. Every order that a creature builds or keeps has a cost of upkeep, and an order left alone decays.
- Death is a law, not a failure state. No creature is exempt, the player included.
- Knowledge of the world is incomplete by construction. A creature that never meets something outside its model of the world stops exploring; an anomaly that breaks the model is a signal to value, not noise to remove (the colony brain already pays a novelty reward).
- Nothing here is a reason to make the world harsh for its own sake: the aim is a world that keeps producing new behaviour, and the rules of Sections 2 and 7 stay in force.

## 9. Horizon 2076

The Ravine is a simulation, and also an early R&D testbed for a long-term goal of its author: by 2076, to create a new kind of autonomous artificial beings that continue human thought, need no biological life support and explore space and the far edges of knowledge on their own.

- The ecosystem, not a protagonist, is the main subject of the world (see the first paragraph of this document). This is the first step towards modelling a non-anthropocentric emergent subject: the subject is a population with its lineage and its accumulated knowledge, not one character.
- The testbed asks one question: under which rules does a population keep producing new behaviour instead of converging. Section 8 is the working answer; the simulation log (`docs/simulation_log.md`) holds the measurements.
- This is a vector, not a schedule. No release content, mechanic or deadline follows from it; the directions that may follow from it are listed in [docs/design/post_v0.1_directions.md](docs/design/post_v0.1_directions.md).

## 10. Principles

1. Do not script what can emerge by itself.
2. Do not single out the player: every rule applies equally to everyone; outcomes follow from gifts and choices and are not levelled.
3. Rules are data that can be changed.
4. Appearance, including the camera view angle, must not change the essence of the world.
5. Nothing should hinder the scale of life.
6. The view angle belongs to the viewer, not to the world.
7. The world grows with the player and is never too easy.
8. Finitude and imperfection are safeguards against stagnation: no state of the world is final, and death is not removed to optimise the system.
9. Levers for the player's experience (Section 6) are allowed: they change how cheaply or how often a law is computed, never what the law is.

---

*The Ravine is a place where nobody is in charge, and the world lives even when nobody is looking at it.*
