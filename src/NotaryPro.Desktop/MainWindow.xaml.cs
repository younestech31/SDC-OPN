using System.IO;
using System.Windows;
using Microsoft.Win32;
using NotaryPro.Desktop.ViewModels;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Desktop;

public partial class MainWindow : Window
{
    private readonly SqliteOfficeDatabase _database;

    public MainWindow(SqliteOfficeDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        InitializeComponent();
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        var confirmation = MessageBox.Show(
            this,
            "سيتم إنشاء نسخة كاملة من قاعدة المكتب، مشفرة بعبارة المرور نفسها التي تفتح بها القاعدة. " +
            "احتفظ بعبارة المرور؛ لا يمكن فتح النسخة عند فقدها. اختر وسيطاً محلياً أو خارجياً مصرحاً، " +
            "ولا تحفظ النسخة في مجلد سحابي أو مشترك عام. هل تريد المتابعة؟",
            "تأكيد النسخ الاحتياطي",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);

        if (confirmation != MessageBoxResult.OK)
            return;

        var dialog = new SaveFileDialog
        {
            Title = "حفظ النسخة الاحتياطية المشفرة",
            Filter = "قاعدة بيانات مشفرة (*.db)|*.db",
            DefaultExt = ".db",
            AddExtension = true,
            OverwritePrompt = false,
            CheckPathExists = true,
            FileName = $"ComptaOPN-backup-{DateTime.Now:yyyyMMdd-HHmmss}.db"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        if (File.Exists(dialog.FileName))
        {
            MessageBox.Show(
                this,
                "الملف المحدد موجود بالفعل. اختر اسماً جديداً؛ لا يستبدل التطبيق النسخ السابقة.",
                "النسخة موجودة",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (DataContext is MainWindowViewModel viewModel)
            viewModel.ReportBackupStatus("جارٍ إنشاء النسخة الاحتياطية المشفرة...");

        try
        {
            var backup = await _database.CreateEncryptedBackupAsync(dialog.FileName);
            if (DataContext is MainWindowViewModel vm)
            {
                vm.ReportBackupStatus(
                    $"اكتمل النسخ الاحتياطي. الحجم: {backup.SizeBytes:N0} بايت. SHA-256: {backup.Sha256}");
            }

            MessageBox.Show(
                this,
                $"تم إنشاء النسخة الاحتياطية المشفرة والتحقق من سلامتها.\n\n" +
                $"المسار: {backup.FilePath}\n" +
                $"الحجم: {backup.SizeBytes:N0} بايت\n" +
                $"SHA-256: {backup.Sha256}\n\n" +
                "احتفظ بعبارة مرور القاعدة مع النسخة في مكان آمن منفصل.",
                "نجاح النسخ الاحتياطي",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            if (DataContext is MainWindowViewModel vm)
                vm.ReportBackupStatus($"فشل النسخ الاحتياطي: {exception.Message}");

            MessageBox.Show(
                this,
                $"تعذر إنشاء النسخة الاحتياطية. لم يُعلن النجاح.\n{exception.Message}",
                "فشل النسخ الاحتياطي",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
