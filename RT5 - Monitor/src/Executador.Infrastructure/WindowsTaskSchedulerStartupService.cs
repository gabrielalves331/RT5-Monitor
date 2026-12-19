using System.Diagnostics;
using System.Security;
using System.Text;
using Executador.Core.Configuration;

namespace Executador.Infrastructure;

/// <summary>
/// Registra/remove a inicialização automática com o Windows via Agendador de Tarefas
/// (Task Scheduler), com privilégios elevados e argumento --minimized.
/// Necessário porque o Windows bloqueia aplicativos requireAdministrator em shell:startup.
/// </summary>
public sealed class WindowsTaskSchedulerStartupService : IStartupRegistrationService
{
    public const string TaskName = "RT5-Monitor";

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool IsEnabled()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            var result = RunSchtasks($"/Query /TN \"{TaskName}\"");
            return result.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Inicialização automática suportada apenas no Windows.");

        if (!enabled)
        {
            var deleteResult = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            // Se a tarefa já não existir, considera desativado com sucesso.
            if (deleteResult.ExitCode != 0 && IsEnabled())
                throw new InvalidOperationException($"Não foi possível remover a tarefa agendada: {deleteResult.Output}");
            return;
        }

        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            throw new InvalidOperationException("Não foi possível localizar o executável atual para agendar a inicialização.");

        var workingDirectory = Path.GetDirectoryName(executablePath)
            ?? throw new InvalidOperationException("Não foi possível determinar a pasta do executável.");

        var userId = string.IsNullOrWhiteSpace(Environment.UserDomainName)
            ? Environment.UserName
            : $"{Environment.UserDomainName}\\{Environment.UserName}";

        var xml = BuildTaskXml(userId, executablePath, workingDirectory);
        var tempXmlPath = Path.Combine(Path.GetTempPath(), $"rt5-monitor-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tempXmlPath, xml, Encoding.Unicode);
            var createResult = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
            if (createResult.ExitCode != 0)
                throw new InvalidOperationException($"Falha ao registrar no Agendador de Tarefas: {createResult.Output}");
        }
        finally
        {
            try
            {
                if (File.Exists(tempXmlPath))
                    File.Delete(tempXmlPath);
            }
            catch
            {
                // Ignora falha na limpeza de arquivo temporário.
            }
        }
    }

    internal static string BuildTaskXml(string userId, string executablePath, string workingDirectory)
    {
        var escapedUser = SecurityElement.Escape(userId);
        var escapedExe = SecurityElement.Escape(executablePath);
        var escapedDir = SecurityElement.Escape(workingDirectory);

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Inicia o RT5 Monitor minimizado na bandeja do sistema ao fazer logon no Windows.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{escapedUser}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{escapedUser}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{escapedExe}</Command>
                  <Arguments>--minimized</Arguments>
                  <WorkingDirectory>{escapedDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Não foi possível iniciar o schtasks.exe.");

        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(10_000);

        var combined = string.Join(" ", new[] { stdout.Trim(), stderr.Trim() }.Where(s => !string.IsNullOrEmpty(s)));
        return (process.ExitCode, combined);
    }
}
