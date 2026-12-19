# RT5 Monitor

Aplicativo Windows em C#/.NET 10 e WPF para monitoramento modular de CPU e GPU, preparado para integração futura com o visor First Player RT5.

> **Etapa atual:** painel local e coleta de hardware. A comunicação com o visor não está implementada; o protocolo deverá ser investigado e documentado antes dessa etapa.

## Requisitos

- Windows 10/11 x64 (WPF e coleta real de sensores são Windows-only).
- .NET 10 SDK.
- Visual Studio Code e extensão **C# Dev Kit** (ou a extensão C# da Microsoft).
- Drivers de chipset/GPU instalados. Algumas leituras podem depender de permissões elevadas ou do suporte do driver.

## Abrir e executar no VS Code

1. Abra no VS Code a pasta `RT5 - Monitor` (esta pasta, que contém `RT5-Monitor.slnx`).
2. No terminal integrado do PowerShell, valide o SDK e compile/teste:

   ```powershell
   dotnet --version
   dotnet test .\RT5-Monitor.slnx
   ```

3. Execute o dashboard:

   ```powershell
   dotnet run --project .\src\Executador.app\Executador.App.csproj
   ```

O aplicativo requer token administrativo (`requireAdministrator`, `uiAccess=false`). Ao iniciá-lo de uma sessão sem elevação, o Windows apresenta o UAC; em um contexto já elevado, o Windows pode iniciar sem exibir outro diálogo. Confirme a solicitação para abrir o dashboard; se selecionar **Não** ou fechar o UAC, o processo não inicia e nenhum dashboard é aberto. O aplicativo não tenta contornar o UAC nem instala drivers. Uma segunda execução autorizada encerra-se ao detectar a instância já aberta, sem criar outra janela. Como o Windows processa o manifesto antes do código do aplicativo, uma nova invocação pode mostrar o UAC antes dessa verificação.

Também é possível abrir `RT5-Monitor.slnx` no VS Code e usar o painel C# Dev Kit. O build WPF e a coleta de hardware precisam ser executados no Windows; o sandbox Linux desta implementação valida os projetos e testes, mas não consulta sensores Windows.

### Publicar para Windows

O manifesto é associado ao projeto WPF, portanto o requisito UAC permanece no executável `apphost` produzido pelo publish, não depende de iniciar pelo Visual Studio Code:

```powershell
dotnet publish .\src\Executador.app\Executador.App.csproj -c Release -r win-x64 --self-contained false
```

Execute `src\Executador.app\bin\Release\net10.0-windows\win-x64\publish\Executador.App.exe` e confirme o UAC. Essa publicação framework-dependent requer o .NET 10 Desktop Runtime instalado. Para validar o comportamento em Windows 10/11, autorize e confira o dashboard/sensores; cancele a solicitação e confirme que não abre janela. Um segundo launch autorizado não deve criar outro dashboard.

## O que o painel mostra

O dashboard apresenta identificação de CPU/GPU quando publicada pelo provedor, temperatura e utilização se os sensores estiverem disponíveis, seleção fixa Temperatura/Desempenho para cada componente e alternância automática opcional, independente para CPU e GPU. Leituras ausentes são mostradas como **Indisponível**, nunca substituídas por estimativas.

O botão **Exportar diagnóstico** salva, sob solicitação, o inventário de hardware/sensores e o estado do LibreHardwareMonitor e PawnIO para investigar leituras ausentes.

## Alternância inteligente

Com a alternância automática (desativada por padrão) ativada, abaixo de 30% solicita temperatura e acima de 70% solicita desempenho. Em 30%, em 70% e entre esses limites mantém a modalidade atual. A condição deve permanecer por 5 segundos antes da troca.

As preferências são salvas em `%LOCALAPPDATA%\RT5-Monitor\settings.json`. O intervalo inicial de leitura é 1 segundo. Limites, intervalo e estabilidade estão preparados na configuração para personalização futura.

## Estrutura

`src/Executador.Core` contém domínio e regra de alternância; `src/Executador.Hardware`, o provedor de sensores e adaptadores; `src/Executador.Infrastructure`, preferências locais; `src/Executador.Display`, o contrato futuro sem protocolo; e `src/Executador.app`, a interface WPF. Os testes do domínio ficam em `tests/Executador.Core.Tests`.

Veja [arquitetura](docs/architecture/README.md), [compatibilidade](docs/compatibility/README.md) e [investigação do visor](docs/eng_reversa/README.md).
