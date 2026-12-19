# RT5 Monitor

Aplicativo Windows (C# / .NET 10 / WPF) para monitorar **CPU e GPU** e enviar temperatura e utilização em tempo real para o visor externo dos gabinetes **1st Player linha RT** (testado no **RT5**).

Criado para substituir o aplicativo oficial da 1st Player (`1ST PC Monitoring.exe`), que não reconhece placas de vídeo **AMD Radeon RX** (como a RX 6600), oferecendo também controle independente por componente, minimização para a bandeja e inicialização automática limpa no Windows.

> **Importante:** este projeto é exclusivo para **Windows 10/11 x64** (WPF, coleta real de sensores e comunicação USB HID nativa do Windows). Veja também o guia rápido em [INSTRUCOES.txt](INSTRUCOES.txt).

## Funcionalidades

- **Suporte amplo de hardware:** lê temperatura e utilização de CPUs (AMD/Intel) e GPUs (AMD Radeon RX, NVIDIA e Intel) via `LibreHardwareMonitorLib`. Leituras ausentes são exibidas como **Indisponível** no painel e `--` no visor (nunca substituídas por zero ou estimativas).
- **Comunicação USB HID nativa com o visor RT5:** conecta diretamente ao dispositivo `VID 0x5131` / `PID 0x2007` via API HID do Windows (`hid.dll`, `setupapi.dll`, `kernel32.dll`), sem depender da `CyUSB.dll`.
- **Modos independentes para CPU e GPU:** escolha fixa (**Temperatura** ou **Desempenho / utilização**) ou **alternância automática inteligente** separada para CPU e GPU (o controlador TM1721 do visor RT5 possui bits independentes para cada lado).
- **Bandeja do sistema (System Tray):** ao minimizar (`_`), o app vai para perto do relógio mantendo o visor atualizado; duplo clique reabre o painel; fechar no `X` ou em **Sair (desligar visor)** encerra o app e envia o pacote de desligamento (`0x0F`) ao gabinete.
- **Inicialização automática com o Windows:** opção integrada no rodapé que registra o app no **Agendador de Tarefas** (`Task Scheduler`) com privilégios elevados e argumento `--minimized` (sem pedir UAC a cada boot e sem desativar a segurança do Windows).
- **Diagnóstico em 1 clique:** o botão **Exportar diagnóstico** gera um relatório completo dos sensores de hardware e das interfaces USB HID detectadas.

## Requisitos

- Windows 10 ou Windows 11 (64-bit / x64).
- Para usar o executável publicado (`publish/win-x64`): **.NET 10 Desktop Runtime (x64)**.
- Para compilar a partir do código-fonte: **.NET 10 SDK**.
- Permissão de Administrador (solicitada via UAC ao abrir manualmente) para leitura de sensores de CPU/GPU.

## Como usar

1. **Feche completamente o `1ST PC Monitoring.exe`** original (inclusive na bandeja do relógio) para liberar o dispositivo USB HID do gabinete.
2. Mantenha todos os arquivos da pasta publicada juntos em uma pasta fixa (por exemplo, `C:\Programas\RT5-Monitor\`).
3. Execute `Executador.App.exe` e confirme a solicitação de administrador (UAC).
4. Confira o selo verde **`VISOR RT5 · CONECTADO`** no canto superior direito.
5. *(Opcional)* No rodapé do painel, mantenha **Minimizar para a bandeja perto do relógio** marcada e marque **Iniciar minimizado com o Windows** para o app subir automaticamente escondido ao ligar o PC.

### Por que não usar `shell:startup`?

O Windows ignora silenciosamente qualquer programa ou atalho cujo manifesto exige administrador (`requireAdministrator`) dentro da pasta `shell:startup`. Por isso, o aplicativo (e o procedimento manual em [INSTRUCOES.txt](INSTRUCOES.txt)) utiliza o **Agendador de Tarefas do Windows** com `RunLevel = Highest` e argumento `--minimized`.

## Compilar e publicar a partir do código-fonte

```powershell
dotnet --version
dotnet test .\RT5-Monitor.slnx
dotnet run --project .\src\Executador.app\Executador.App.csproj
```

Para gerar a pasta pronta para distribuição (`win-x64`):

```powershell
dotnet publish .\src\Executador.app\Executador.App.csproj -c Release -r win-x64 --self-contained false
```

## Alternância inteligente

Com a alternância automática ativada em um componente, utilização estritamente abaixo de **30%** seleciona temperatura e estritamente acima de **70%** seleciona utilização/desempenho, após permanecer estável por **5 segundos**. Preferências são salvas em `%LOCALAPPDATA%\RT5-Monitor\settings.json`.

## Estrutura do projeto

- `src/Executador.Core`: domínio, preferências e regra de alternância (`IndicatorModeController`).
- `src/Executador.Display`: codificador do protocolo TM1721 (`Rt5PacketEncoder`) e transporte USB HID nativo (`Rt5HidDisplayTransport`).
- `src/Executador.Hardware`: coleta de sensores via LibreHardwareMonitor e adaptadores por fabricante.
- `src/Executador.Infrastructure`: persistência JSON local e integração com o Agendador de Tarefas do Windows.
- `src/Executador.app`: interface WPF, ícone da bandeja (`TrayIconController`) e controle de instância única.
- `tests/Executador.Core.Tests`: testes unitários de alternância, política AMD e vetores byte a byte do protocolo RT5.

Veja também [documentação do protocolo (engenharia reversa)](docs/eng_reversa/README.md), [arquitetura](docs/architecture/README.md) e [compatibilidade](docs/compatibility/README.md).
