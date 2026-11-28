# Tip Calculator

A Windows desktop app that shares out a restaurant's monthly cash tips, built from
`Tip_Calculator_Project_Brief.docx` (version 1.2). The manager counts the cash, enters the staff
and their hours, and the app works out each person's tip, which notes and coins go in each
envelope, and keeps a permanent history.

- **Installer:** `dist\TipCalculatorSetup.exe`: one file, about 47 MB. It needs nothing else
  installed, works offline, and no administrator password is needed.
- **Built with:** C# / .NET 10 (WPF), SQLite, Inno Setup (option 1 in brief section 9).

---

## Installing on the restaurant PC

1. Copy `TipCalculatorSetup.exe` to the PC (USB stick, email, download) and double-click it.
2. Windows may show **"Windows protected your PC"**, because the installer isn't code-signed.
   Click **More info → Run anyway**.
3. Click through the installer. It adds a **desktop shortcut** and a **Start Menu** entry.

To uninstall, go to **Settings → Apps → Installed apps → Tip Calculator → Uninstall**.
Uninstalling keeps the tip records, so reinstalling brings everything back.

**Where the data lives:** `%LOCALAPPDATA%\TipCalculator\TipCalculator.db` (one SQLite file).
Every change is saved straight away. An automatic copy is made each day the app is opened (the
last 14 are kept), and **Settings → Back up now** copies the data to a USB stick or folder.
**Restore from a backup** replaces the data, after first saving a safety copy of the current data.

## Monthly routine (brief section 7.1)

1. **Staff tab:** add anyone new; deactivate anyone who has left (their history is kept).
2. **New Tip Sheet:** check the start date (filled in as the day after the last period) and
   pick the end date (**End of month** does it in one click).
3. Count the cash and type how many of each note and coin. The total updates as you type.
4. Check the **static (fixed) amounts**. Last period's amounts are filled in; add the tip
   counters with **Add someone**.
5. Enter everyone's **hours**. For the general manager, choose *Work it out*, *Enter an amount*
   or *Nothing this period*.
6. Click **Calculate** (or press F5) and check the results, then **Save tip sheet** (Ctrl+S).
7. Open **Payout Breakdown**, click **Print table and envelope slips…**, pack each envelope with
   the notes and coins shown, and tick each person off.

If you close the app halfway through, the unfinished tip sheet is brought back next time.

## How the numbers are worked out

The calculation follows brief section 6 step by step:
total → minus static amounts → 90 % floor / 10 % chefs → chefs by hours → GM = top chef rounded to
€5 → floor pool minus GM → floor staff by hours → check that everything adds up to the total.

The payout breakdown follows section 5.9: whole-euro payouts, then each denomination (largest
first) is shared in proportion to what people are still owed. Leftover pieces go to the largest
fractions, and €1 coins finish each envelope. Before handing out each denomination the app
checks that the smaller coins can still finish everyone. If an envelope still can't be made
exact, it swaps pieces between two envelopes, then rearranges more widely, and only warns you,
in plain words, if no exact payout is possible.

Both worked examples in the brief (sections 6.4 and 5.9) come out **exactly** as printed, and
automated tests check this.

## Decisions on the open questions (brief section 11)

| # | Question | Decision in this version |
|---|----------|--------------------------|
| Q1 | Leftover euros / rounding | Nearest euro, as in the brief's example. The leftover stays in the tip box, and the next tip sheet reminds you to count it. Settings also offer *always round down* and *share out every euro*. If the pot doesn't have the coins to leave the leftover behind (e.g. €1 left but no €1 coins), it is shared out instead and the screen says who got the extra euro. |
| Q2 | GM rounding | Nearest €5, halfway rounds up (€52.40 → €50, €52.50 → €55). Settings can switch to *always up* or *always down*. |
| Q3 | No chefs in a period | Tick **No chefs worked this period**: the floor staff share the whole remainder, and the GM amount is typed in (or set to nothing). Without the tick the app asks for chef hours. |
| Q4 | Cents or €100+ notes | Not in this version: €50 down to €1, as in the brief's table. The list of notes and coins is defined in one place (`Denominations.cs`) if this changes. |
| Q5 | Chef and floor in the same period | No. A person has hours in one section only, plus any static amount (double entry). |
| Q6 | Fixed 90/10 split? | Editable in **Settings**. Each saved sheet keeps the split it was worked out with. |
| Q7 | Password | None. The data is private to the Windows account it's installed under. |
| Q8 | Excel / PDF | Yes. Any saved sheet exports to Excel or PDF from **History**, staff profiles export to Excel, and sheets, payout tables and envelope slips can be printed. |
| Q9 | Anyone treated differently in the payout? | No, everyone is treated the same, as in the brief's example. |

Other choices worth knowing:

- Hours-based shares are split to the cent so that every sheet adds up exactly (the "largest
  remainder" method). For the brief's example this gives the same figures as ordinary rounding.
- People with no hours aren't added to the saved sheet.
- Staff profiles count tip periods that **end** between the chosen dates (e.g. a tax year).
- Editing a saved sheet keeps the rules it was saved with, and asks before overwriting.
- Only one copy of the app can be open at a time, so two windows can't overwrite each other.

## Acceptance checklist (brief section 13)

| Requirement | How it's met |
|---|---|
| Installs and runs with no programming tools | Self-contained installer (bundles .NET). Tested with a silent install, run and uninstall. |
| Staff added/edited/deactivated; deactivated staff still in old records | Staff tab; covered by database tests. |
| Cash total correct for every combination | Live total; unit tests. |
| Start date = previous end + 1 day, changeable | Tip Sheet step 1; database test. |
| Worked example 6.4 gives exactly the same results | `WorkedExampleTests.Calculation_matches_section_6_4_exactly` |
| All payouts add up to the total cash | Step 8 check on screen; tested on thousands of random sheets. |
| Saved sheets appear in History, can be reopened and edited | History tab → Edit this sheet. |
| Staff profile totals and monthly history | Staff Profiles tab; database tests. |
| Payout uses only the counted notes and coins | Allocator tests (thousands of random pots, compared against a brute-force checker). |
| Mix in proportion; example 5.9 gives the same result | `WorkedExampleTests.Payout_breakdown_matches_section_5_9_exactly` |
| Envelopes + leftover = cash total; slips print | Used / In pot / Left over rows; print preview. |
| Data kept after closing; can be backed up | SQLite file, automatic daily backups, backup/restore tests. |

## Building from source

**You need:** the [.NET 10 SDK](https://dotnet.microsoft.com/download) and
[Inno Setup](https://jrsoftware.org/isinfo.php) 6.3 or later (version 7 was used).

```powershell
# Tests + self-contained publish + installer → dist\TipCalculatorSetup.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1            # add -Version 1.1.0 for a new version

# Just the tests
dotnet test tests\TipCalculator.Tests

# Run the app from source, with a separate practice data folder and the brief's example staff
dotnet run --project src\TipCalculator.App -- --data-dir C:\Temp\TipPractice --seed-example
```

Command-line options: `--data-dir <folder>` uses a different data folder (the `TIPCALC_DATA_DIR`
environment variable does the same); `--seed-example` adds the brief's nine example staff to an
empty data file; `--snapshot-dir <folder>` is a test hook used for automated screenshot checks.

The build script publishes into `%TEMP%\TipCalculatorBuild`, so the large build files aren't
synced to OneDrive. The app icon is drawn by `tools\make-icon.ps1`.

### Project layout

```
src/TipCalculator.Core   Calculation rules (TipShareCalculator) and the payout breakdown
                         (PayoutPlanner, PayoutAllocator). No UI, no database. Fully tested.
src/TipCalculator.Data   SQLite storage: staff, tip sheets, profiles, settings, backup/restore.
src/TipCalculator.App    The WPF app: tabs, printing, Excel/PDF export, installer icon.
tests/                   83 automated tests (worked examples, rules, payouts, data, exports).
installer/               Inno Setup script.
build.ps1                One-step build.
```

### Licences

Every component is MIT, Apache-2.0 or public domain (see `THIRD-PARTY-NOTICES.txt`). Note that
**PDFsharp/MigraDoc is pinned to 6.2.4**, because version 6.5 changed to the AGPL licence with a
runtime licence check. Don't upgrade it without checking the licence.
