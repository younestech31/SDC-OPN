using Microsoft.Win32;
using System.Windows;

namespace NotaryPro.Desktop;

public partial class DatabasePasswordWindow : Window
{
    private readonly bool _creating;
    private bool _restoreMode;
    private string? _restorePath;

    public DatabasePasswordWindow(bool creating)
    {
        InitializeComponent();
        _creating = creating;

        ModeDescriptionText.Text = creating
            ? "هذه أول مرة. أنشئ عبارة مرور قوية لا تقل عن 12 محرفاً، واحتفظ بها في مكان آمن. لا يمكن استعادة البيانات إذا فُقدت."
            : "أدخل عبارة المرور لفتح قاعدة البيانات المشفّرة الموجودة على هذا الجهاز.";

        ConfirmPanel.Visibility = creating ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => PassphraseBox.Focus();
    }

    public string EnteredPassphrase => PassphraseBox.Password;
    public bool RestoreRequested { get; private set; }
    public string? RestorePath => _restorePath;

    public void ClearPassword()
    {
        PassphraseBox.Clear();
        ConfirmPassphraseBox.Clear();
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "اختيار النسخة الاحتياطية المشفرة",
            Filter = "قاعدة بيانات مشفرة (*.db)|*.db|جميع الملفات (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        _restorePath = dialog.FileName;
        _restoreMode = true;

        PassphraseBox.Clear();
        ConfirmPassphraseBox.Clear();
        ConfirmPanel.Visibility = Visibility.Collapsed;
        RestoreBackupButton.Visibility = Visibility.Collapsed;
        ContinueButton.Content = "تأكيد الاستعادة";
        ModeDescriptionText.Text =
            "أدخل عبارة مرور النسخة الاحتياطية المحددة. لا تنشئ عبارة مرور جديدة. " +
            "إذا كانت قاعدة موجودة على هذا الجهاز، فسيحفظ التطبيق نسخة رجوع منها قبل الاستبدال.";

        PassphraseBox.Focus();
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        var passphrase = PassphraseBox.Password;
        if (passphrase.Length < 12)
        {
            MessageBox.Show(
                this,
                "يجب أن تتكون عبارة المرور من 12 محرفاً على الأقل.",
                "عبارة مرور غير كافية",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            PassphraseBox.Focus();
            return;
        }

        if (_restoreMode)
        {
            var confirmation = MessageBox.Show(
                this,
                $"سيتم فحص النسخة المحددة قبل الاستبدال. إذا وُجدت قاعدة حالية ومفتوحة بالمفتاح نفسه، " +
                $"سيتم حفظ نسختها السابقة باسم ملف مستقل.\n\nالنسخة: {_restorePath}\n\nهل تريد المتابعة؟",
                "تأكيد استعادة قاعدة البيانات",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);

            if (confirmation != MessageBoxResult.OK)
                return;

            RestoreRequested = true;
            DialogResult = true;
            return;
        }

        if (_creating && !string.Equals(
                passphrase, ConfirmPassphraseBox.Password, StringComparison.Ordinal))
        {
            MessageBox.Show(
                this,
                "عبارتا المرور غير متطابقتين.",
                "تأكيد عبارة المرور",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            ConfirmPassphraseBox.Clear();
            ConfirmPassphraseBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
