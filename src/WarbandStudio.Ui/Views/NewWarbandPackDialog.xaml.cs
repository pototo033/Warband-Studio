using System.IO;
using System.Windows;
using WarbandStudio.Ui.ViewModels;

namespace WarbandStudio.Ui.Views;

public partial class NewWarbandPackDialog : Window
{
    public NewWarbandPackDialog(string projectKey)
    {
        InitializeComponent();
        NameInput.Text = string.IsNullOrWhiteSpace(projectKey) ? "新建原版战帮.pack" : projectKey + "_warband.pack";
    }

    public string FileName => NameInput.Text.Trim();
    public WarbandStart Mode => WuuTemplate.IsChecked == true ? WarbandStart.Template
        : VanillaUi.IsChecked == true ? WarbandStart.VanillaUi : WarbandStart.Vanilla;

    private void Create(object sender, RoutedEventArgs e)
    {
        if (FileName.Length == 0 || FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || FileName.StartsWith('.'))
        {
            MessageBox.Show(this, "请填写有效的 Pack 文件名。");
            return;
        }
        DialogResult = true;
    }
}
