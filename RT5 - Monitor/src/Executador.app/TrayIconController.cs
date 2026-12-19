using System.Reflection;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Executador.App;

/// <summary>
/// Controla o ícone na área de notificação (bandeja perto do relógio) e seu menu de contexto.
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _statusMenuItem;
    private readonly Drawing.Icon _icon;
    private bool _balloonShown;
    private bool _disposed;

    public TrayIconController(Action onOpenRequested, Action onExitRequested)
    {
        _icon = LoadEmbeddedIcon();

        var menu = new Forms.ContextMenuStrip();

        var openItem = new Forms.ToolStripMenuItem("Abrir RT5 Monitor")
        {
            Font = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold)
        };
        openItem.Click += (_, _) => onOpenRequested();

        _statusMenuItem = new Forms.ToolStripMenuItem("Visor RT5: aguardando...")
        {
            Enabled = false
        };

        var exitItem = new Forms.ToolStripMenuItem("Sair (desligar visor)");
        exitItem.Click += (_, _) => onExitRequested();

        menu.Items.Add(openItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_statusMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "RT5 Monitor",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => onOpenRequested();
    }

    public void UpdateDisplayStatus(bool connected, string badgeText)
    {
        if (_disposed)
            return;

        _statusMenuItem.Text = connected ? "Visor RT5: Conectado" : "Visor RT5: Não conectado";

        // NotifyIcon.Text no Windows tem limite máximo de 63 caracteres.
        var tooltip = $"RT5 Monitor · {(connected ? "Visor conectado" : "Visor desconectado")}";
        _notifyIcon.Text = tooltip.Length <= 63 ? tooltip : tooltip[..63];
    }

    public void ShowMinimizedHintOnce()
    {
        if (_disposed || _balloonShown)
            return;

        _balloonShown = true;
        _notifyIcon.ShowBalloonTip(
            timeout: 2500,
            tipTitle: "RT5 Monitor",
            tipText: "Continuando na bandeja do sistema. Dê duplo clique no ícone para reabrir.",
            tipIcon: Forms.ToolTipIcon.Info);
    }

    private static Drawing.Icon LoadEmbeddedIcon()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("Executador.App.Assets.rt5-monitor.ico");
        if (stream is not null)
            return new Drawing.Icon(stream);

        return Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
