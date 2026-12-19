# Compatibilidade e disponibilidade de sensores

A detecção é baseada nos tipos e nomes efetivamente publicados pelo LibreHardwareMonitorLib (versão 0.9.6) no Windows. O projeto registra adaptadores para:

| Família identificada pelo provedor | Tipos atendidos |
| --- | --- |
| AMD | GPU AMD; CPU genérica apenas se o nome reportado identificar AMD, Ryzen, Threadripper ou EPYC |
| NVIDIA | GPU NVIDIA |
| Intel | GPU Intel; CPU genérica apenas se o nome reportado identificar Intel, Xeon, Pentium, Celeron ou Atom |

O LibreHardwareMonitor usa `HardwareType.Cpu` para os processadores em vez de separar o tipo por fabricante. Por isso, o adaptador AMD/Intel só associa uma CPU quando o seu nome reportado contém um identificador explícito de fabricante/família; CPU não reconhecida permanece indisponível. GPUs são associadas aos tipos específicos publicados pelo provedor.

Essa tabela não garante acesso a todos os modelos ou a todos os sensores. A presença do dispositivo, temperatura e utilização são campos independentes: a GPU pode ser identificada mesmo sem temperatura, por exemplo. O aplicativo representa cada leitura ausente como indisponível. Não há fallback inventado, temperatura derivada, utilização presumida ou compatibilidade atribuída a hardware não reconhecido.

Acesso depende do modelo, BIOS/firmware, versão do driver, suporte da biblioteca e permissões. Alguns sensores podem exigir execução elevada; o aplicativo não ativa nem instala driver de kernel automaticamente. Se os dados não aparecerem, consulte o status exibido e verifique os drivers/permissões. Alterar permissões deve ser uma decisão do usuário.

Para o caso de Ryzen 5 5600GT que apresenta CPU a 0 °C, veja o [relatório de investigação AMD](amd-cpu-temperature-investigation.md). A aplicação inclui exportação do inventário bruto dos sensores e informa se o PawnIO está instalado.

## Limite deste ambiente de desenvolvimento

O agente foi executado em sandbox Linux ARM64, não em um computador Windows com o hardware do usuário. Assim, não há leitura real do PC de desenvolvimento disponível nesta sessão. A compilação cruzada e os testes de domínio podem ser verificados no sandbox; a validação de telemetria e da janela WPF precisa ser feita em Windows com o hardware/driver alvo.
