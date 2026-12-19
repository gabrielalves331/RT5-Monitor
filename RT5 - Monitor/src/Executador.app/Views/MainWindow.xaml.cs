using System.Windows;
using Microsoft.Win32;
using Executador.App.ViewModels;

namespace Executador.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void ExportDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
            return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar diagnóstico de sensores",
            FileName = $"rt5-sensor-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            DefaultExt = ".txt",
            Filter = "Relatório de texto (*.txt)|*.txt"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            await viewModel.ExportDiagnosticsAsync(dialog.FileName);
            System.Windows.MessageBox.Show(this, "O diagnóstico foi exportado. Confira o nome e o valor dos sensores CPU e PawnIO.",
                "RT5 Monitor", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Não foi possível exportar o diagnóstico: {ex.Message}",
                "RT5 Monitor", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
