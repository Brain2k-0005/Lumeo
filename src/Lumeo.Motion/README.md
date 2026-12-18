# Lumeo.Motion

Motion primitives for [Lumeo](https://www.nuget.org/packages/Lumeo) —
`AnimatedBeam`, `BlurFade`, `BorderBeam`, `CodeMorph`, `Confetti`, `Dock`, `Envelope`,
`FocusLens`, `HoldButton`, `Keycaps`, `LiquidGauge`, `MarkingMenu`, `Marquee`, `MorphPopover`,
`NumberTicker`, `OrbitingIcons`, `PageFlip`, `PhotoStraighten`, `ShimmerButton`,
`SlideToConfirm`, `Sparkles`, `SpinViewer`, `SplitFlapText`, `SpoilerText`, `TextPath`,
`TextReveal`. Magic UI / Aceternity-style components for
`AnimatedBeam`, `ArcList`, `BlurFade`, `BorderBeam`, `ClickStack`, `Confetti`, `Dock`, `Envelope`, `FanHover`, `HoldButton`, `LiquidGauge`,
`MarkingMenu`, `Marquee`, `MorphPopover`, `NumberTicker`, `PageFlip`, `PhotoStraighten`,
`ShimmerButton`, `SlideToConfirm`, `Sparkles`, `SpinViewer`, `SpoilerText`, `TextReveal`. Magic UI / Aceternity-style components for
`AnimatedBeam`, `BlurFade`, `BorderBeam`, `Confetti`, `Dock`, `Envelope`, `HoldButton`, `LiquidGauge`,
`MarkingMenu`, `Marquee`, `MorphingDock`, `MorphPopover`, `NumberTicker`, `PageFlip`, `PhotoStraighten`,
`ShimmerButton`, `SlideToConfirm`, `Sparkles`, `SpinViewer`, `SpoilerText`, `StoryPlayer`, `TextReveal`. Magic UI / Aceternity-style components for
high-energy Blazor interfaces. Most are pure CSS; a few use a small JS interop module.

Install alongside the Lumeo core package — it registers no services of its own.

## Install

```bash
dotnet add package Lumeo
dotnet add package Lumeo.Motion
```

```csharp
// Program.cs
builder.Services.AddLumeo();   // the only DI call — core and every satellite share it
```

```html
<!-- host page (index.html / App.razor) -->
<script src="_content/Lumeo.Motion/js/motion-interop.js"></script>
```

## Usage

```razor
@using Lumeo

<Marquee PauseOnHover="true">
    <div class="mx-6 text-sm font-medium text-muted-foreground">Acme Corp</div>
    <div class="mx-6 text-sm font-medium text-muted-foreground">Globex</div>
</Marquee>
```

Full docs: https://lumeo.nativ.sh/components/marquee
