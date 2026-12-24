# Water reflections

Shader: `Assets/Shaders/Water/Water.shader`, pass ForwardLit. Water blocks: [world.md](world.md); URP SSR for water and ripples: [graphics.md](graphics.md).

## Layers of the reflection

| Layer | Function | Source | Presets |
|---|---|---|---|
| Sky | `ReflectSky` | Default reflection cube, rendered from the skybox | All |
| Ravine wall | `ReflectWall` | Ray against the profile `_RavineProfile`, lit by sun and ambient, haze `_BackdropHaze` | All |
| Shore, trees, creatures | `ReflectShore` | March through the depth texture, colour from the opaque texture | Medium and above |

- `DayCycle` switches the default reflection to the skybox when the scene has no custom cubemap, and refreshes it with every environment update.
  So any change of `Skybox.shader` reaches the water by itself. Lit objects receive the same cube, scaled by the reflection intensity of the scene.
- The water reads the cube without that intensity; its own scale is `ReflectionGain` in the material.
- Cloud meshes are not in the cube. `SkyCover.Value` greys the reflected sky instead (`OvercastReflection`).
- The wall is analytic because `RavineBackdrop` is drawn after the opaque texture is taken and is missing from the depth texture.
- `WallColor` is the mean of the cliff texture; change it together with the texture.

## Shore march

- `GraphicsOptions.WaterSteps` gives the steps: Low 0, Medium 8, High 12, Ultra 16, then four halvings around the hit.
- `ClientGraphics` writes `_WaterReflection` per camera before URP reads the camera data: x steps, y cloud cover. Only the main base camera marches.
- With steps above zero it asks for the depth and opaque textures on that camera. The size of the copy is the opaque downsampling of the URP asset (a quarter).
- A ray that leaves the screen, passes behind an object or finds no depth falls back to the sky and the wall.
- Transparent objects (clouds, rain, leaves in the transparent queue) are not reflected.
- With `_SCREEN_SPACE_REFLECTION` on, URP SSR replaces all three layers.
- `DebugView` 1 in the material shows the reflection alone.
