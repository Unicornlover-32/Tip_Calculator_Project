using TipCalculator.Core;
using TipCalculator.Data;

namespace TipCalculator.App.Services;

/// <summary>
/// The staff from the brief's worked example (section 6.4). Added when the app is started with
/// <c>--seed-example</c> and the data file has no staff yet — handy for training and demonstrations.
/// </summary>
public static class ExampleData
{
    public static void AddExampleStaff(TipDatabase database)
    {
        if (database.GetStaff().Count > 0)
        {
            return;
        }

        (string Name, StaffSection Section, bool IsGm)[] people =
        [
            ("General Manager", StaffSection.Floor, true),
            ("Mary", StaffSection.Floor, false),
            ("Sean", StaffSection.Floor, false),
            ("Aoife", StaffSection.Floor, false),
            ("Luke", StaffSection.Floor, false),
            ("Chef A", StaffSection.Chef, false),
            ("Chef B", StaffSection.Chef, false),
            ("Chef C", StaffSection.Chef, false),
            ("Office admin", StaffSection.Static, false),
        ];

        foreach (var (name, section, isGm) in people)
        {
            database.AddStaff(new StaffMember { Name = name, Section = section, IsGeneralManager = isGm });
        }
    }
}
