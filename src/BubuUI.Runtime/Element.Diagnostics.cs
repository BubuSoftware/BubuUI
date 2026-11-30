namespace BubuUI;

public abstract partial class Element
{
    // The renderer draws this as a final overlay, outside the ownership/input tree.
    internal Element? InspectionTarget { get; set; }
}
