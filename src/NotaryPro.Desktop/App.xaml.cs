using System.IO;
using System.Threading;
using System.Windows;
using NotaryPro.Application.Workspace;
using NotaryPro.Desktop.ViewModels;
using NotaryPro.Infrastructure.Clock;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Desktop;

public partial class App : System.Windows.Application
{
    private Mutex? _instanceMutex;
    private SqliteOfficeDatabase? _database;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var ownsMutex = false;
        try
        {
            _instanceMutex = new Mutex(true, @"Local\ComptaOPN.SingleInstance", out ownsMutex);
            if (!ownsMutex)
            {
                MessageBox.Show(
                    "التطبيق يعمل بالفعل في جلسة أخرى. أغلق النافذة المفتوحة أولاً.",
                    "ComptaOPN",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Shutdown(0);
                return;
            }

            var dataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ComptaOPN",
                "Data");
            var databasePath = Path.Combine(dataDirectory, "office.db");
            var isNewDatabase = !File.Exists(databasePath);

            var opened = false;
            var failedAttempts = 0;

            while (!opened)
            {
                var passwordWindow = new DatabasePasswordWindow(isNewDatabase);
                if (passwordWindow.ShowDialog() != true)
                {
                    Shutdown(0);
                    return;
                }

                var passphrase = passwordWindow.EnteredPassphrase;
                var restoreRequested = passwordWindow.RestoreRequested;
                var restorePath = passwordWindow.RestorePath;
                passwordWindow.ClearPassword();

                if (restoreRequested)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(restorePath))
                            throw new InvalidOperationException("لم يتم تحديد ملف النسخة الاحتياطية.");

                        var restore = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                            restorePath,
                            databasePath,
                            passphrase);

                        isNewDatabase = false;
                        var previousDatabaseMessage = restore.PreservedPreviousDatabasePath is null
                            ? "لم تكن هناك قاعدة سابقة في هذا المسار."
                            : $"تم حفظ القاعدة السابقة في:\n{restore.PreservedPreviousDatabasePath}";

                        MessageBox.Show(
                            $"{previousDatabaseMessage}\n\nتمت استعادة النسخة والتحقق منها. سيُفتح التطبيق الآن.",
                            "نجاح الاستعادة",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                    }
                    catch (Exception restoreException)
                    {
                        MessageBox.Show(
                            $"تعذرت استعادة النسخة. لم يعلن التطبيق نجاح العملية.\n{restoreException.Message}",
                            "فشل الاستعادة",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                        continue;
                    }
                }

                _database = new SqliteOfficeDatabase(databasePath, passphrase);
                try
                {
                    await _database.InitializeAsync();
                    opened = true;
                }
                catch (Exception) when (!isNewDatabase && failedAttempts < 2)
                {
                    failedAttempts++;
                    _database.Dispose();
                    _database = null;

                    MessageBox.Show(
                        $"تعذر فتح قاعدة البيانات. تحقق من عبارة المرور أو سلامة الملف.\nالمحاولة {failedAttempts} من 3.",
                        "تعذر فتح قاعدة البيانات",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }

            var files = new SqliteOfficeFileRepository(_database!);
            var movements = new SqliteCashMovementRepository(_database!);
            var parties = new SqliteOfficePartyRepository(_database!);
            var clock = new SystemClock();

            var workspace = new OfficeWorkspaceService(files, movements, clock);
            var partyService = new OfficePartyService(files, parties, clock);
            var opnLedger = new OpnLedgerService(
                new SqliteOpnLedgerRepository(_database!),
                clock);
            var sdcLedger = new SdcLedgerService(
                new SqliteSdcLedgerRepository(_database!),
                clock);
            var reconciliation = new TreasuryReconciliationService(
                new SqliteTreasuryReconciliationRepository(_database!),
                clock);
            var clientSubledger = new SdcClientSubledgerService(
                new SqliteSdcClientSubledgerRepository(_database!),
                clock);
            var partyFileRoles = new PartyFileRoleService(
                new SqlitePartyFileRoleRepository(_database!),
                clock);
            var incomingLoanCheques = new IncomingLoanChequeService(
                new SqliteIncomingLoanChequeRepository(_database!),
                clock);
            var officeDepositRepository = new SqliteOfficeDepositRepository(_database!);
            var officeDeposits = new OfficeDepositService(
                officeDepositRepository,
                clock);
            var taxVerifications = new TaxVerificationService(
                officeDepositRepository,
                new SqliteTaxVerificationRepository(_database!),
                clock);
            var depositSettlements = new DepositSettlementService(
                officeDepositRepository,
                new SqliteTaxVerificationRepository(_database!),
                new SqliteDepositSettlementRepository(_database!),
                clock);
            var promoterPaymentEligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(_database!));
            var promoterPaymentBatches = new PromoterPaymentBatchService(
                promoterPaymentEligibility,
                new SqlitePromoterPaymentBatchRepository(_database!));
            var promoterPaymentCheques = new PromoterPaymentChequeService(
                promoterPaymentBatches,
                new SqlitePromoterPaymentChequeRepository(_database!));
            var viewModel = new MainWindowViewModel(
                workspace, partyService, opnLedger, sdcLedger, reconciliation, clientSubledger,
                partyFileRoles, incomingLoanCheques, officeDeposits, taxVerifications, depositSettlements,
                promoterPaymentEligibility, promoterPaymentBatches, promoterPaymentCheques);

            await viewModel.InitializeAsync();

            var window = new MainWindow(_database!) { DataContext = viewModel };
            MainWindow = window;
            window.Show();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"تعذر تشغيل ComptaOPN.\n{exception.Message}",
                "ComptaOPN",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _database?.Dispose();

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex may not be owned when startup exited early.
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        base.OnExit(e);
    }
}
