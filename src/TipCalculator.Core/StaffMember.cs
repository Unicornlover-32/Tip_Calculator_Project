namespace TipCalculator.Core;

/// <summary>A member of staff (brief section 5.3).</summary>
public sealed class StaffMember
{
    public long Id { get; set; }

    public string Name { get; set; } = "";

    public StaffSection Section { get; set; }

    /// <summary>True for the general manager. The GM is always in the floor section.</summary>
    public bool IsGeneralManager { get; set; }

    /// <summary>Inactive staff no longer appear on new tip sheets but keep all their history.</summary>
    public bool IsActive { get; set; } = true;

    public StaffMember Clone() => (StaffMember)MemberwiseClone();

    public override string ToString() => Name;
}
