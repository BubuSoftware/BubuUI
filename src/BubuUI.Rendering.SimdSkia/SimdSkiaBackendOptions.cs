namespace BubuUI.Rendering.SimdSkia;

/// <summary>Options for the offscreen SimdSkia CPU backend.</summary>
public sealed class SimdSkiaBackendOptions
{
    /// <summary>Accepted for source compatibility; this backend is always CPU/SIMD.</summary>
    public bool UseCpu { get; set; } = true;

    /// <summary>Validate command nesting (clip/layer/transform) before rendering.</summary>
    public bool ValidateDisplayList { get; set; }
}

/// <summary>Options for the on-screen SimdSkia surface backend.</summary>
public sealed class SimdSkiaSurfaceOptions
{
    /// <summary>Requested pacing mode. The CPU presenter still uses the host's frame clock.</summary>
    public bool PreferVsync { get; set; } = true;

    /// <summary>Accepted for source compatibility; SimdSkia always rasterizes in managed code.</summary>
    public bool UseSoftwareRasterizer { get; set; } = true;

    /// <summary>Accepted for source compatibility; validation is performed by the CPU renderer.</summary>
    public bool ValidateDisplayList { get; set; }
}
