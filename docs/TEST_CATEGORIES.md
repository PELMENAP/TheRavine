# Unity test categories

Use the category filter in Unity Test Runner or pass `-testCategory "Core;Regression"` to the Editor test run. The semicolon selects either category. Clear the filter to run the full suite.

Every concrete fixture in `Assets/Tests` has an NUnit `[Category("…")]` attribute. A method can add another category. For example, a memory allocation check on a Core fixture runs under both Core and Performance. Selecting both runs the case once.

| Category | Scope |
|---|---|
| Core | Gameplay, algorithms, UI and system contracts |
| Regression | Save compatibility, failure recovery, lifecycle and fixed reproduction cases |
| Assets | Project data, prefabs, scenes and build settings |
| Balance | Tuning ranges, relationships and progression |
| Performance | Allocation checks, measurements and performance telemetry |
| Fuzz | Generated inputs, malformed model data and randomized operation sequences |
| Experiments | Experiment arms, interventions and scenario configuration |

Give new fixtures the category that best describes their primary purpose. Add method categories for checks that should also run independently. Keep the full suite enabled for unfiltered runs.
