using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Core.Payouts;
using TipCalculator.Data;

namespace TipCalculator.App.ViewModels;

public sealed record HistoryRowViewModel(TipPeriodSummary Summary)
{
    public long Id => Summary.Id;

    public string PeriodText => Summary.PeriodText;

    public string TotalText => Display.Money(Summary.Total);

    public string PaidText => Summary.EnvelopeCount == 0
        ? "–"
        : Summary.PaidCount == Summary.EnvelopeCount
            ? "All paid ✓"
            : $"{Summary.PaidCount} of {Summary.EnvelopeCount}";

    public string Warning => Summary.PayoutMethod == AllocationMethod.Incomplete ? "Payout needs attention" : "";
}

public sealed record CashLineViewModel(string Label, string QuantityText, string ValueText);

/// <summary>Everything about one saved tip sheet, shown on the History tab.</summary>
public sealed class SheetDetailsViewModel
{
    public SheetDetailsViewModel(TipSheet sheet)
    {
        Sheet = sheet;
        Title = $"Tip sheet · {sheet.PeriodText}";
        SavedText = Display.SavedLine(sheet) +
                    (sheet.ImportedFrom is { Length: > 0 } file ? $" (file “{file}”)" : "");
        Result = new TipResultViewModel(sheet.Result);
        CashLines = Denominations.All
            .Select((d, i) => new CashLineViewModel(
                $"{Denominations.Label(d)} {Denominations.KindLabel(d)}s",
                sheet.Input.Cash.Quantities[i].ToString(Display.Culture),
                Display.Money(sheet.Input.Cash.Quantities[i] * d)))
            .ToList();
        CashTotalText = Display.Money(sheet.Input.Cash.Total);
        var payout = sheet.Payout;
        PayoutText = payout.IsBlocked
            ? payout.BlockingError!
            : $"{Display.Plural(payout.Envelopes.Count, "envelope")}, {payout.Envelopes.Count(e => e.IsPaid)} ticked as paid · " +
              (payout.AllExact
                  ? $"all exact · {Display.Euros(payout.LeftOverTotal)} left in the pot"
                  : $"{Display.Euros(payout.ShortfallTotal)} could not be made up from the pot");
    }

    public TipSheet Sheet { get; }

    public string Title { get; }

    public string SavedText { get; }

    public TipResultViewModel Result { get; }

    public IReadOnlyList<CashLineViewModel> CashLines { get; }

    public string CashTotalText { get; }

    public string PayoutText { get; }
}

/// <summary>The History tab: every saved tip sheet, newest first (brief section 5.7, F7).</summary>
public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;

    [ObservableProperty]
    private HistoryRowViewModel? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(ShowPayoutCommand), nameof(PrintCommand),
        nameof(ExportExcelCommand), nameof(ExportPdfCommand), nameof(DeleteCommand))]
    private SheetDetailsViewModel? _details;

    [ObservableProperty]
    private string _countText = "";

    public HistoryViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        Reload();
    }

    public ObservableCollection<HistoryRowViewModel> Rows { get; } = [];

    public bool HasDetails => Details is not null;

    public void Reload()
    {
        long? keep = Selected?.Id;
        Rows.Clear();
        foreach (var period in _services.Database.GetPeriods())
        {
            Rows.Add(new HistoryRowViewModel(period));
        }

        CountText = Rows.Count == 0 ? "No tip sheets saved yet." : $"{Display.Plural(Rows.Count, "tip sheet")}, newest first.";
        var again = Rows.FirstOrDefault(r => r.Id == keep);
        Selected = again;
        LoadDetails(again);
    }

    partial void OnSelectedChanged(HistoryRowViewModel? value) => LoadDetails(value);

    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void Edit()
    {
        if (Details is { } details)
        {
            _main.EditSheet(details.Sheet.Id);
        }
    }

    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void ShowPayout()
    {
        if (Details is { } details)
        {
            _main.ShowPayoutFor(details.Sheet.Id);
        }
    }

    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void Print()
    {
        if (Details is { } details)
        {
            var sheet = details.Sheet;
            PrintService.ShowPreview($"Tip sheet {sheet.PeriodText}", size => PrintService.SheetDocument(size, sheet));
        }
    }

    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void ExportExcel() => Export("Excel workbook (*.xlsx)|*.xlsx", ".xlsx", ExportService.SheetToExcel);

    /// <summary>
    /// Brings tip sheets that were exported to Excel back into History (for example from another PC, or after starting
    /// again). Each one is checked against a fresh calculation, and everyone on it gets it in their staff profile.
    /// </summary>
    [RelayCommand]
    private void ImportExcel()
    {
        var paths = _services.Dialogs.OpenFiles("Import tip sheets from Excel", "Excel workbooks (*.xlsx)|*.xlsx");
        if (paths.Count == 0)
        {
            return;
        }

        ImportPlan plan;
        try
        {
            using (new WaitCursor())
            {
                plan = ImportPlanner.Plan(paths, _services.Database, _services.Settings, DateTime.Now);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Reading Excel files to import");
            _services.Dialogs.Error("The files couldn't be read.\n\n" + ex.Message);
            return;
        }

        if (!plan.HasSheets)
        {
            _services.Dialogs.Warn(plan.Describe(), "Nothing to import");
            return;
        }

        var sheets = plan.Sheets;
        if (!_services.Dialogs.Confirm(
                plan.Describe() + "\n\nThe tip sheets will be added to History and to everyone's staff profile.\n\n" +
                (sheets.Count == 1 ? "Import it now?" : "Import them now?"),
                "Import from Excel"))
        {
            return;
        }

        try
        {
            using (new WaitCursor())
            {
                _services.Database.ImportSheets(plan.NewStaff, sheets);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Importing tip sheets");
            _services.Dialogs.Error("The tip sheets couldn't be imported. Nothing has been changed.\n\n" + ex.Message);
            return;
        }

        _main.OnSheetsImported(staffAdded: plan.NewStaff.Count > 0);
        var newest = sheets.MaxBy(s => s.EndDate)!;
        Selected = Rows.FirstOrDefault(r => r.Id == newest.Id);
        _main.Toast(sheets.Count == 1 ? $"Tip sheet for {newest.PeriodText} imported." : $"{sheets.Count} tip sheets imported.");
    }

    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void ExportPdf() => Export("PDF document (*.pdf)|*.pdf", ".pdf", ExportService.SheetToPdf);

    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void Delete()
    {
        if (Details is not { } details)
        {
            return;
        }

        var sheet = details.Sheet;
        if (!_services.Dialogs.Confirm(
                $"Delete the tip sheet for {sheet.PeriodText}?\n\nIts cash count, tips and payout breakdown will be removed " +
                "from History and from everyone's staff profile. This can't be undone.",
                "Delete tip sheet"))
        {
            return;
        }

        try
        {
            _services.Database.DeleteSheet(sheet.Id);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Deleting a tip sheet");
            _services.Dialogs.Error("The tip sheet couldn't be deleted.\n\n" + ex.Message);
            return;
        }

        Selected = null;
        _main.OnSheetDeleted(sheet.Id);
        _main.Toast($"Tip sheet for {sheet.PeriodText} deleted.");
    }

    private void Export(string filter, string extension, Action<TipSheet, string> write)
    {
        if (Details is not { } details)
        {
            return;
        }

        var sheet = details.Sheet;
        string? path = _services.Dialogs.SaveFile("Export tip sheet", filter, ExportService.SheetFileName(sheet, extension));
        if (path is null)
        {
            return;
        }

        try
        {
            using (new WaitCursor())
            {
                write(sheet, path);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Exporting a tip sheet");
            _services.Dialogs.Error("The file couldn't be saved. If it's open in another program, close it and try again.\n\n" + ex.Message);
            return;
        }

        if (_services.Dialogs.Confirm(
                $"Saved:\n{path}\n\nExported files aren't locked with your password, so keep this one somewhere private.\n\n" +
                "Do you want to open it now?",
                "Export finished"))
        {
            _services.Dialogs.OpenInWindows(path);
        }
    }

    private void LoadDetails(HistoryRowViewModel? row)
    {
        if (row is null)
        {
            Details = null;
            return;
        }

        var sheet = _services.Database.GetSheet(row.Id);
        Details = sheet is null ? null : new SheetDetailsViewModel(sheet);
    }
}
