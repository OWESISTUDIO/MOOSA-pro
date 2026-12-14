# MOOSApro Nordic Blue review

Base commit b06db498242df406ddc601d7da25364889bf1efc. The source ZIP already includes the changes. To apply the separate patch to a clean checkout of the base, put the patch one directory above the repository and run

    git switch -c nordic-review
    git apply --check ../MOOSApro-Nordic.patch
    git apply ../MOOSApro-Nordic.patch
    git add -A
    git commit -m "Review MOOSApro Nordic preview"

Build with the .NET SDK and .NET Framework 4.8 targeting support. Use a separate test machine. The normal release uses the normal database path. Keep NordicPreview enabled for testing.

    dotnet build Pharmacy.App -c Release -t:Rebuild -p:EnableWindowsTargeting=true -p:NordicPreview=true
    dotnet run --project Pharmacy.Tests -c Release

## Review scope

Shared WPF theme and list/dialog controls, with detailed changes to Billing and Purchases. The surface uses #BDD9F2 with cards #EFF7FF, ink #102842, header #092B51 and action blue #1555B5. Check all screens individually under Windows. No new thermal receipt layout.

Paid and free quantities are separate. Legacy records retain their pack interpretation. Purchase edits and deletions are guarded when stock from that batch has been consumed. Same-day matching lines warn of potential duplication. New purchases have one pending recovery record per user. The supplier return list is a review list of expired and near-expiry stock within 60 days. It does not move stock or supplier balances. New supplier and party forms support Ctrl+Enter to save and add another.

Preview uses sample stock on first run. Normal releases without the external catalog start with an empty catalog instead of demonstration quantities. Preserve a verified independent backup before migrating. Never reopen a migrated database using an old executable. Revert using the original application and its pre-upgrade backup together.

## Verification

349 automated checks passed with the optional external SeaSoft import omitted. A separate synthetic old database migration exercised an old bill, purchase, draft, stock count and return. A synthetic 25,000-product run completed 100 searches in 209 ms on the build host. This timing excludes rendering and does not predict Windows counter speed.

## Windows acceptance checks still required

- Test at 1366 x 768, 125% scaling with the taskbar visible. Inspect long medicine names, large totals, dialogs, navigation, focus and all 17 screen layouts.
- Check F1 help, Ctrl+Tab, Enter navigation, purchase recovery and duplicate warnings. Check admin and cashier permissions separately.
- Check mixed quantities from PREVIEW.txt, expiry, two discounts, GST, drafts, bill copies, edits and full returns. Reconcile balances and stock by batch.
- Compare a physical 80 mm receipt to the original. Test barcode scanner, printer errors and actual SeaSoft import on disposable data.
- Validate installer, offline launch, backups and recovery with System.Data.SQLite on target Windows versions. Sign and review before deployment.
