using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;
using TipCalculator.Core;

namespace TipCalculator.App.ViewModels;

public enum StaffFilter
{
    Active,
    Inactive,
    All,
}

public sealed record StaffRowViewModel(StaffMember Staff)
{
    public string Name => Staff.Name;

    public string SectionText => SectionLabel(Staff);

    public string StatusText => Staff.IsActive ? "Active" : "Inactive";

    public static string SectionLabel(StaffMember staff) =>
        staff.IsGeneralManager
            ? "Floor staff (GM)"
            : staff.Section switch
            {
                StaffSection.Floor => "Floor staff",
                StaffSection.Chef => "Chef",
                _ => "Static amount",
            };
}

/// <summary>The Staff tab: add, edit, deactivate and reactivate staff (brief section 5.3, F3).</summary>
public sealed partial class StaffViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private List<StaffMember> _all = [];

    [ObservableProperty]
    private StaffFilter _filter = StaffFilter.Active;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private StaffRowViewModel? _selected;

    [ObservableProperty]
    private string _countsText = "";

    [ObservableProperty]
    private string? _emptyText;

    [ObservableProperty]
    private bool _isEditorOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExisting), nameof(EditorTitle))]
    private long? _editId;

    [ObservableProperty]
    private string _editName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBeGm))]
    private StaffSection _editSection = StaffSection.Floor;

    [ObservableProperty]
    private bool _editIsGm;

    [ObservableProperty]
    private string? _editError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleActiveText), nameof(StatusDescription))]
    private bool _editIsActive = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDescription))]
    private bool _editHasRecords;

    [ObservableProperty]
    private string _editOriginalName = "";

    public StaffViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        Reload();
    }

    /// <summary>Raised so the view can put the cursor in the Name box.</summary>
    public event Action? FocusNameRequested;

    public ObservableCollection<StaffRowViewModel> Rows { get; } = [];

    public bool IsExisting => EditId is not null;

    public bool CanBeGm => EditSection == StaffSection.Floor;

    public string EditorTitle => EditId is null ? "Add a staff member" : $"Edit {EditOriginalName}";

    public string ToggleActiveText => EditIsActive ? "Deactivate (has left)" : "Reactivate";

    public string StatusDescription => (EditIsActive, EditHasRecords) switch
    {
        (true, true) => "Active. This person is on saved tip sheets, so their records are kept. If they leave, deactivate them.",
        (true, false) => "Active. This person isn't on any saved tip sheets yet.",
        (false, _) => "Inactive. They don't appear on new tip sheets, but all their past records are kept. Reactivate them if they come back.",
    };

    public void Reload()
    {
        long? keep = Selected?.Staff.Id ?? EditId;
        _all = _services.Database.GetStaff().ToList();
        int active = _all.Count(s => s.IsActive);
        CountsText = $"{Display.Plural(active, "active staff member", "active staff members")} · {_all.Count - active} inactive";
        ApplyFilter(keep);
    }

    partial void OnFilterChanged(StaffFilter value) => ApplyFilter(Selected?.Staff.Id);

    partial void OnSearchChanged(string value) => ApplyFilter(Selected?.Staff.Id);

    partial void OnSelectedChanged(StaffRowViewModel? value)
    {
        if (value is not null)
        {
            OpenEditor(value.Staff);
        }
    }

    partial void OnEditSectionChanged(StaffSection value)
    {
        if (value != StaffSection.Floor)
        {
            EditIsGm = false;
        }
    }

    [RelayCommand]
    private void AddNew()
    {
        Selected = null;
        EditId = null;
        EditOriginalName = "";
        EditName = "";
        EditSection = StaffSection.Floor;
        EditIsGm = false;
        EditIsActive = true;
        EditHasRecords = false;
        EditError = null;
        IsEditorOpen = true;
        FocusNameRequested?.Invoke();
    }

    [RelayCommand]
    private void SaveStaff()
    {
        string name = EditName.Trim();
        if (name.Length == 0)
        {
            EditError = "Please enter a name.";
            FocusNameRequested?.Invoke();
            return;
        }

        EditError = null;
        var sameName = _all.Where(s => s.Id != EditId && string.Equals(s.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (sameName.Count > 0 && !_services.Dialogs.Confirm(
                $"There's already a staff member called {name}{(sameName.All(s => !s.IsActive) ? " (inactive)" : "")}.\n\n" +
                "Do you want to save another person with the same name? The app will keep them separate, " +
                "but you may want to add a surname or initial so you can tell them apart.",
                "Same name"))
        {
            return;
        }

        bool isGm = EditSection == StaffSection.Floor && EditIsGm;
        var currentGm = _all.FirstOrDefault(s => s.IsGeneralManager && s.Id != EditId);
        if (isGm && currentGm is not null && !_services.Dialogs.Confirm(
                $"{currentGm.Name} is the general manager at the moment.\n\nMake {name} the general manager instead?",
                "Change general manager"))
        {
            return;
        }

        var staff = new StaffMember
        {
            Id = EditId ?? 0,
            Name = name,
            Section = EditSection,
            IsGeneralManager = isGm,
            IsActive = EditIsActive,
        };

        try
        {
            if (EditId is null)
            {
                _services.Database.AddStaff(staff);
            }
            else
            {
                _services.Database.UpdateStaff(staff);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Saving a staff member");
            _services.Dialogs.Error("The staff member couldn't be saved.\n\n" + ex.Message);
            return;
        }

        bool added = EditId is null;
        EditId = staff.Id;
        if (!staff.IsActive && Filter == StaffFilter.Active)
        {
            Filter = StaffFilter.All;
        }

        Reload();
        Selected = Rows.FirstOrDefault(r => r.Staff.Id == staff.Id);
        _main.OnStaffChanged();
        _main.Toast(added ? $"{name} added." : $"{name} saved.");
    }

    [RelayCommand]
    private void CancelEdit()
    {
        Selected = null;
        IsEditorOpen = false;
        EditError = null;
    }

    [RelayCommand]
    private void ToggleActive()
    {
        if (EditId is not long id || _all.FirstOrDefault(s => s.Id == id) is not { } staff)
        {
            return;
        }

        if (staff.IsActive && !_services.Dialogs.Confirm(
                $"Deactivate {staff.Name}?\n\nThey won't appear on new tip sheets, but all their past records are kept " +
                "and they still show on the Staff Profiles tab. You can reactivate them at any time.",
                "Deactivate staff member"))
        {
            return;
        }

        _services.Database.SetStaffActive(id, !staff.IsActive);
        if (staff.IsActive && Filter == StaffFilter.Active)
        {
            Filter = StaffFilter.All;
        }

        Reload();
        Selected = Rows.FirstOrDefault(r => r.Staff.Id == id);
        _main.OnStaffChanged();
        _main.Toast(staff.IsActive ? $"{staff.Name} deactivated." : $"{staff.Name} reactivated.");
    }

    [RelayCommand]
    private void DeleteStaff()
    {
        if (EditId is not long id || _all.FirstOrDefault(s => s.Id == id) is not { } staff)
        {
            return;
        }

        if (_services.Database.StaffHasRecords(id))
        {
            _services.Dialogs.Warn($"{staff.Name} is on saved tip sheets, so they can't be deleted. Deactivate them instead — their records are kept.");
            return;
        }

        if (!_services.Dialogs.Confirm($"Delete {staff.Name} permanently?\n\nThis can't be undone.", "Delete staff member"))
        {
            return;
        }

        _services.Database.DeleteStaff(id);
        Selected = null;
        IsEditorOpen = false;
        EditId = null;
        Reload();
        _main.OnStaffChanged();
        _main.Toast($"{staff.Name} deleted.");
    }

    private void OpenEditor(StaffMember staff)
    {
        EditId = staff.Id;
        EditOriginalName = staff.Name;
        EditName = staff.Name;
        EditSection = staff.Section;
        EditIsGm = staff.IsGeneralManager;
        EditIsActive = staff.IsActive;
        EditHasRecords = _services.Database.StaffHasRecords(staff.Id);
        EditError = null;
        IsEditorOpen = true;
        OnPropertyChanged(nameof(EditorTitle));
    }

    private void ApplyFilter(long? keepSelectedId)
    {
        string search = Search.Trim();
        var visible = _all
            .Where(s => Filter switch
            {
                StaffFilter.Active => s.IsActive,
                StaffFilter.Inactive => !s.IsActive,
                _ => true,
            })
            .Where(s => search.Length == 0 || s.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new StaffRowViewModel(s))
            .ToList();

        var editId = EditId;
        bool editorOpen = IsEditorOpen;
        Rows.Clear();
        foreach (var row in visible)
        {
            Rows.Add(row);
        }

        var keep = Rows.FirstOrDefault(r => r.Staff.Id == keepSelectedId);
        if (keep is not null)
        {
            Selected = keep;
        }
        else if (editorOpen)
        {
            // Keep the editor open (e.g. while adding someone) even if the list changed.
            EditId = editId;
            IsEditorOpen = true;
        }

        EmptyText = Rows.Count > 0
            ? null
            : _all.Count == 0
                ? "No staff yet. Click “Add a staff member” to get started."
                : "Nobody matches. Try “Everyone” or clear the search box.";
    }
}
