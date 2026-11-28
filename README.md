# Tip Calculator

A Windows desktop app that shares out a restaurant's monthly cash tips, built from
`Tip_Calculator_Project_Brief.docx` (version 1.2). The manager counts the cash, enters the staff
and their hours, and the app works out each person's tip, which notes and coins go in each
envelope, and keeps a permanent history.

- **Installer:** `dist\TipCalculatorSetup.exe`: one file, about 47 MB. It needs nothing else
  installed, works offline, and no administrator password is needed.
- **Private:** the tip records are locked with a password and encrypted on disk. The app never
  connects to the internet, and the records are only stored on this PC.
- **Built with:** C# / .NET 10 (WPF), SQLite with SQLite3 Multiple Ciphers, Inno Setup (option 1 in
  brief section 9).

---

## Installing on the restaurant PC

1. Copy `TipCalculatorSetup.exe` to the PC (USB stick, email, download) and double-click it.
2. Windows may show **"Windows protected your PC"**, because the installer isn't code-signed.
   Click **More info → Run anyway**.
3. Click through the installer. It adds a **desktop shortcut** and a **Start Menu** entry.
4. The first time it opens, Tip Calculator asks you to **create a password**, then shows a
   **recovery code**. Write the code down or print it, and keep it away from the PC. (Updating from
   version 1.0? The same screen appears once, and your existing records are locked with the new
   password.)

To uninstall, go to **Settings → Apps → Installed apps → Tip Calculator → Uninstall**.
Uninstalling keeps the tip records (still locked), so reinstalling brings everything back.

**Where the data lives:** `%LOCALAPPDATA%\TipCalculator`. `TipCalculator.db` holds the records,
encrypted, and `TipCalculator.key` is the key file that your password opens. Every change is saved
straight away. A locked copy is made automatically each day the app is opened (the last 14 are
kept), and **Settings → Back up now** saves a locked backup (`.tipbackup`) to a USB stick or folder.
**Restore from a backup** replaces the data, after first saving a safety copy of the current data.
It also accepts the unlocked `.db` backups made by version 1.0.

## Password and privacy

- **The password** is asked for every time the app opens. It must be at least 8 characters, and a
  few words together are easiest to remember. Change it in **Settings → Password**.
- **Locking:** the **Lock** button (top right) hides everything until the password is typed
  again. The app also locks itself after 15 minutes without use; choose a different time (or
  *Never*) in **Settings → Password**. Nothing you're typing is lost when it locks.
- **Forgotten password:** click **Forgot your password?** and type the recovery code, then choose
  a new password. **Settings → Password → Get a new recovery code** replaces a lost code (your
  password is needed). Without the password or the recovery code, the records can't be opened by
  anyone, including you, so keep the code safe.
- **What's protected:** the data file, the automatic backups, the safety copies and backups made
  with *Back up now* are all encrypted (ChaCha20-Poly1305 via SQLite3 Multiple Ciphers). Your password
  isn't stored anywhere: it unlocks a random 256-bit key (PBKDF2-SHA256, 600,000 rounds, and AES-GCM).
  The recovery code unlocks a second copy of that key. Each backup carries its own copy of the
  key file, so it can be restored on another PC with the password that was in use when it was made,
  or with the recovery code. After a password change, older backups still open with the old password.
- **Offline:** the app never connects to the internet, and none of its own code can (an automated
  test checks this). If you save an export or a backup into a folder that OneDrive, Dropbox,
  Google Drive, iCloud or Box copies to the internet, the app warns you first.
- **Exports aren't locked:** Excel and PDF files are ordinary files, so keep them somewhere private.
- **Upgrading from 1.0:** the first start locks the existing data file and turns the old automatic
  backups and safety copies into locked backups. The unlocked copies are overwritten and deleted.
  Copies made elsewhere before the update (exports, `.db` backups on a USB stick) aren't changed.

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

**Rounding to whole euros (since 1.1):** chefs are rounded **up** to the next euro whenever they
have any cents (€69.33 → €70, €104.00 stays €104). Floor staff, including the general manager,
are rounded **down** (€592.89 → €592). Someone with only a static amount goes to the nearest euro.
Whatever is left over stays in the tip box for next month. In the rare case that the pot can't
cover every chef's rounding up, the chefs with the smallest cents are rounded down instead, and
the payout screen says so. The other roundings (nearest euro, always down, share every euro) are
still in **Settings → Cash payouts**. Saved tip sheets keep the rounding they were worked out with.

Both worked examples in the brief (sections 6.4 and 5.9) come out **exactly** as printed, and
automated tests check this. Example 5.9 uses *round everyone to the nearest euro*. With the new
default, Aoife gets €592 instead of €593 and Chef C €70 instead of €69 (still €1 left over).

## Importing tip sheets from Excel

**History → Import from Excel…** brings tip sheets that Tip Calculator exported to Excel back in,
for example from another PC, or after starting again on a new one. You can pick several files at
once. Each sheet becomes a History entry, and everyone on it gets it in their **Staff Profile**.

- People are matched to the Staff list by name (capitals and extra spaces don't matter). Anyone
  not on the list is added: as current staff if they're on the most recent tip sheet, otherwise as
  inactive. You're shown who will be added before anything is saved.
- Every sheet is worked out again from its cash count and hours, and must come to exactly the
  figures in the file. A file that was changed by hand is turned down, with the first differences
  listed, so wrong amounts can't reach anyone's profile. The envelopes and the paid ticks are
  kept exactly as they were in the file.
- A tip period that's already in History isn't imported twice. To replace it, delete it first.
  Periods that only overlap are imported, with a note.
- Files exported by 1.0 work too. Exports from 1.1 also carry the rules they were worked out with
  (as hidden document properties), so the import is exact even for unusual settings.
- Imported sheets say so in History ("imported from Excel" plus the file name) and can be edited
  like any other.

## Decisions on the open questions (brief section 11)

| # | Question | Decision in this version |
|---|----------|--------------------------|
| Q1 | Leftover euros / rounding | Since 1.1: chefs rounded up, floor staff (and the GM) rounded down; static-only amounts to the nearest euro. The leftover stays in the tip box, and the next tip sheet reminds you to count it. Settings also offer *nearest euro* (as in the brief's example), *always round down* and *share out every euro*. If the pot doesn't have the coins to leave the leftover behind (e.g. €1 left but no €1 coins), it is shared out instead, chefs keeping their rounding up, and the screen says who got the extra euro. |
| Q2 | GM rounding | Nearest €5, halfway rounds up (€52.40 → €50, €52.50 → €55). Settings can switch to *always up* or *always down*. |
| Q3 | No chefs in a period | Tick **No chefs worked this period**: the floor staff share the whole remainder, and the GM amount is typed in (or set to nothing). Without the tick the app asks for chef hours. |
| Q4 | Cents or €100+ notes | Not in this version: €50 down to €1, as in the brief's table. The list of notes and coins is defined in one place (`Denominations.cs`) if this changes. |
| Q5 | Chef and floor in the same period | No. A person has hours in one section only, plus any static amount (double entry). |
| Q6 | Fixed 90/10 split? | Editable in **Settings**. Each saved sheet keeps the split it was worked out with. |
| Q7 | Password | Since 1.1: yes. A password is created on the first start and asked for every time; the data and backups are encrypted, there's a recovery code for a forgotten password, and the app locks itself when left alone. See *Password and privacy*. |
| Q8 | Excel / PDF | Yes. Any saved sheet exports to Excel or PDF from **History**, staff profiles export to Excel, and sheets, payout tables and envelope slips can be printed. Since 1.1, exported tip sheets can be imported back into History. |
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
| Mix in proportion; example 5.9 gives the same result | `WorkedExampleTests.Payout_breakdown_matches_section_5_9_exactly` (nearest-euro rounding); the 1.1 default is checked by `PayoutRoundingTests`. |
| Envelopes + leftover = cash total; slips print | Used / In pot / Left over rows; print preview. |
| Data kept after closing; can be backed up | Encrypted SQLite file, automatic daily backups, backup/restore tests (`SecurityTests`). |

## Building from source

**You need:** the [.NET 10 SDK](https://dotnet.microsoft.com/download) and
[Inno Setup](https://jrsoftware.org/isinfo.php) 6.3 or later (version 7 was used).

```powershell
# Tests + self-contained publish + installer → dist\TipCalculatorSetup.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1            # add -Version 1.2.0 for a new version

# Just the tests
dotnet test tests\TipCalculator.Tests

# Run the app from source, with a separate practice data folder and the brief's example staff
dotnet run --project src\TipCalculator.App -- --data-dir C:\Temp\TipPractice --seed-example
```

Command-line options: `--data-dir <folder>` uses a different data folder (the `TIPCALC_DATA_DIR`
environment variable does the same; each folder has its own password); `--seed-example` adds the
brief's nine example staff to an empty data file; `--snapshot-dir <folder>` is a test hook used for
automated screenshot checks: windows then open off-screen without taking the focus.

The build script publishes into `%TEMP%\TipCalculatorBuild`, so the large build files aren't
synced to OneDrive. The app icon is drawn by `tools\make-icon.ps1`.

### Project layout

```
src/TipCalculator.Core   Calculation rules (TipShareCalculator) and the payout breakdown
                         (PayoutPlanner, PayoutAllocator). No UI, no database. Fully tested.
src/TipCalculator.Data   Encrypted SQLite storage: staff, tip sheets, profiles, settings.
                         Security/: the password key file, recovery codes, backups (DataVault).
src/TipCalculator.App    The WPF app: tabs, password and lock screens, printing, Excel/PDF
                         export and Excel import, installer icon.
tests/                   160 automated tests (worked examples, rules, payouts, rounding, data,
                         encryption and backups, Excel import, exports, offline check).
installer/               Inno Setup script.
build.ps1                One-step build.
```

### Licences

Every component is MIT, Apache-2.0 or public domain (see `THIRD-PARTY-NOTICES.txt`). Note that
**PDFsharp/MigraDoc is pinned to 6.2.4**, because version 6.5 changed to the AGPL licence with a
runtime licence check. Don't upgrade it without checking the licence.

Encryption comes from **SQLite3 Multiple Ciphers** (`SQLite3MC.PCLRaw.bundle`, MIT), used with
`Microsoft.Data.Sqlite.Core`. Don't add the plain `Microsoft.Data.Sqlite` package back: it bundles
a second, unencrypted SQLite. The data file uses the library's default cipher (ChaCha20-Poly1305),
so a future version must keep reading that format.
