# Water: reflections, refraction, wind and rain on the surface

Shader: `Assets/Shaders/Water/Water.shader`. Water blocks: [world.md](world.md); URP SSR for water and the ripples of bodies: [graphics.md](graphics.md).

## Layers of the reflection

| Layer | Function | Source | Presets |
|---|---|---|---|
| Sky | `ReflectSky` | The formula of the skybox, `Assets/Shaders/Include/SkyColor.hlsl` | All |
| Mountain range | `RavineRayCover` | Ray against the range `_RavineRidge`, lit by sun and ambient | All |
| Shore, trees, creatures | `ReflectShore` | March through the depth texture, colour from the opaque texture | Medium and above |

- `Skybox.shader` and the water share `SkyAirAt` and `SkyFinish`, so a change of the sky formula reaches both. The disc of the sun, the moon and the stars are only in the skybox.
- `SkyGlobals` copies the look of the skybox material to `_RavineSky` with every environment update of `DayCycle`.
  A new sky parameter goes into both `SkyOfMaterial` and `SkyOfGlobals` (`Assets/Shaders/Include/SkyGlobals.hlsl`, shared with the backdrop).
- The default reflection cube is not used: the game scene has a custom source without a cubemap, which is black.
- Cloud meshes are not reflected. `SkyCover.Value` greys the reflected sky instead (`OvercastReflection`).
- The range is computed because `RavineBackdrop` is drawn after the opaque texture is taken and is missing from the depth texture.
  `RavineRayCover` in `Assets/Shaders/Include/RavineProfile.hlsl` samples the same grid of heights as the backdrop, at five points along the ray.
  It ends along x with the backdrop mesh (`_RavineProfile.w`), softly. `_BackdropHaze` dissolves the reflection into the sky behind it, so no edge is seen.
- `WallColor` is the mean of the cliff texture; change it together with the texture.

## Shore march

- `GraphicsOptions.WaterSteps` gives the steps: Low 0, Medium 10, High 16, Ultra 24, then four halvings around the hit.
- `ClientGraphics` writes `_WaterReflection` per camera before URP reads the camera data: x steps, y cloud cover. Only the main base camera marches.
- With steps above zero it asks for the depth and opaque textures on that camera.
- A ray that leaves the screen, passes behind an object or finds no depth falls back to the sky and the wall.
- Transparent objects (clouds, rain) are not reflected. With `_SCREEN_SPACE_REFLECTION` on, URP SSR replaces all three layers.
- `DebugView` 1 in the material shows the reflection alone, 5 the normal.

## Refraction

- `RefractedUV` shifts the look at the bottom by the slope of the surface and the depth (`RefractionStrength`). A shifted point in front of the water is refused.
- The shifted depth also colours the water; foam and the shore edge keep the straight depth.
- The bottom from the opaque texture replaces the frame behind the water. Low and bottomless pixels (`RefractionDeepest`) keep the plain blend.
- `GraphicsProfileSetup.EnsureOpaqueCopy` sets the opaque texture of the HighFidelity pipeline to full size, else the bottom is blurred. Save the asset in version control.

## Wind and rain

- `ReadSurface` builds the normal for both passes. `rough` is 0 for a mirror, 1 for a strong gust or a downpour; it scales the small ripples and dims the reflection (`RoughDarkening`).
- Wind comes from `_WeatherWind` at the camera. Gust patches travel by `_WeatherShift.zw`, the integral of that wind from `WeatherView`, so a turn of the wind does not make them jump.
- Rain comes from the weather map at the pixel (`SampleWeather`). `RainRingSlope` draws rings up to `RainRingReach`; farther rain only roughens the water.
- The large waves of the vertex stage do not depend on the wind.
