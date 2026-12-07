// Compatibility enums for VelloSurfaceOptions diagnostics. These mirror the
// VelloSharp option surface so BubuUI callers compile unchanged; the vello-csharp
// backend rasterizes CPU-side and presents via wgpu, so they are informational.

namespace BubuUI.Rendering.Vello;

public enum AntialiasingMode
{
    Area,
    Msaa8,
    Msaa16,
}

public enum WgpuBackend
{
    Vulkan,
    Gl,
    Dx11,
    Dx12,
    Metal,
    BrowserWebGpu,
}

public enum PresentMode
{
    AutoVsync,
    AutoNoVsync,
    Fifo,
    FifoRelaxed,
    Immediate,
    Mailbox,
}
