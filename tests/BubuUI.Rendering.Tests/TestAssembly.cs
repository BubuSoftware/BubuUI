using Xunit;

// These tests share native GPU resources and process-wide theme/text services.
// Parallel collections can exhaust the device or race global service replacement.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
