# Investigação: temperatura da CPU AMD em 0 °C

**Data:** 2026-12-19  
**Hardware informado:** AMD Ryzen 5 5600GT with Radeon Graphics; AMD Radeon RX 6600; Windows.  
**Provider em uso:** `LibreHardwareMonitorLib` 0.9.6, confirmado no `Executador.Hardware.csproj` e no `project.assets.json`.

## Conclusão

A causa técnica do zero foi identificada no caminho de leitura do LibreHardwareMonitor 0.9.6: a CPU AMD Ryzen (`Amd17Cpu`) consulta o registrador SMN por meio do módulo `AmdFamily17`, que depende do driver PawnIO. Quando não consegue abrir/usar PawnIO, a implementação PawnIO dessa versão devolve um buffer de saída zerado; `ReadSmn` retorna `0`. O código AMD decodifica esse registrador e publica `Core (Tctl/Tdie)` com valor numérico `0`, em vez de `null`/erro. Nosso seletor aceitava qualquer valor finito — incluindo zero — e o escolhia como temperatura.

O mecanismo do provider está confirmado no código e o teste informado pelo usuário confirma a causa operacional no PC alvo: com PawnIO `2.1.0.0` instalado, a temperatura não era disponibilizada sem elevação; executando como administrador, `Core (Tctl/Tdie)` publicou `61,75 °C`. Assim, nesse ambiente o acesso sem privilégios administrativos impedia a leitura útil, não a ausência do PawnIO. A execução atual do agente é Linux ARM64 e não reproduz a interação UAC/hardware Windows. O relatório exportado inclui estado de elevação, versão do PawnIO, todos os sensores com identificadores/nomes/tipos/valores e o relatório nativo para auditoria detalhada.

## Fontes primárias e evidência

- **Código da versão exata do pacote 0.9.6, commit `3d331e3370efb858411f19511373eff65a218701`:** [`Amd17Cpu.cs`](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Cpu/Amd17Cpu.cs) lê temperatura via `AmdFamily17.ReadSmn`, decodifica o registrador e atribui `Core (Tctl/Tdie)`.
- **Mesmo commit:** [`AmdFamily17.cs`](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/PawnIo/AmdFamily17.cs) devolve o primeiro valor da resposta do módulo PawnIO; [`PawnIo.cs`](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/PawnIo/PawnIo.cs) retorna um vetor de zeros quando o handle do driver não está carregado.
- **Relato upstream de sintoma idêntico:** [LibreHardwareMonitor issue #2348](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/issues/2348): `Core (Tctl/Tdie)` sempre zero e HWiNFO lê normal; em comentário posterior, o usuário identifica PawnIO ausente como causa e observa que o app GUI pede instalação, mas usar a DLL não o faz.
- **Relato de regressão:** [LibreHardwareMonitor issue #1937](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/issues/1937): Ryzen Tctl/Tdie zero; relatos de recuperação após instalar PawnIO.
- **Instruções oficiais da biblioteca:** [README do LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor#developer-information) registra que alguns sensores precisam de direitos de administrador e explica que PawnIO fornece acesso ao hardware; o instalador é incluído na aplicação GUI, não automaticamente por qualquer consumidor da biblioteca.

Os relatos corroboram o mecanismo do provider; para o Ryzen 5 5600GT concreto, o teste do usuário estabelece que elevar o processo tornou a leitura válida.

## Arquivos envolvidos

- `src/Executador.Hardware/LibreHardwareMonitorService.cs`: inicia a biblioteca, agora verifica se PawnIO está instalado em Windows e reporta aviso quando uma CPU AMD foi identificada sem esse driver. Exporta todos os sensores e estado do provider, sob solicitação do usuário.
- `src/Executador.Hardware/VendorHardwareAdapters.cs`: enumerava sensores de CPU e GPU. O filtro antigo era `SensorType.Temperature && float.IsFinite(Value)`; zero é finito, portanto não era descartado.
- `src/Executador.Core/Monitoring/AmdCpuTemperaturePolicy.cs`: política nova, usada somente para temperatura de CPU AMD, reconhece Tctl/Tdie, CPU Package e CPU Die; rejeita valores zero/não finitos e deixa a métrica nula quando não há leitura térmica válida.
- `src/Executador.app/ViewModels/MainWindowViewModel.cs` e `Views/MainWindow.*`: formatam `null` como **Indisponível** e oferecem exportação diagnóstica via botão **Exportar diagnóstico**.

A utilização da CPU não foi modificada. A seleção e leitura da GPU não foram modificadas. Intel e outros caminhos de temperatura mantêm a lógica anterior. A dependência `LibreHardwareMonitorLib` 0.9.6 foi mantida: a evidência aponta uma condição do driver/acesso e a nossa aceitação indevida de zero, não justifica substituir o provider.

## Sensores observados no PC do usuário

A captura inicial mostrava temperatura CPU `0,0 °C`, utilização CPU `3%`, e GPU RX 6600 com `39,0 °C`/`4%`. No teste posterior relatado pelo usuário, `Core (Tctl/Tdie)` foi válido a `61,75 °C` sob elevação, com PawnIO `2.1.0.0`. Ainda não recebemos o inventário bruto exportado com ID do sensor, tipo e associação completa de hardware; portanto, não afirmamos resultados para `CPU Die` ou `CPU Package` que não tenham sido observados.

O inventário contém hardware e sub-hardware, ID de hardware, ID de sensor (hardware ID + índice LHM), nome, tipo, valor (`null` escrito literalmente quando indisponível), mínimo e máximo, além do relatório nativo. `null`, sensor ausente ou falha de atualização aparecem distintos de zero.

## Permissões e procedimento recomendado no Windows

1. No dashboard atualizado, selecione **Exportar diagnóstico** e salve o `.txt`.
2. Verifique as linhas `PawnIO instalado` e `Executando como administrador`. Se PawnIO não estiver instalado, siga as instruções/instalador da aplicação oficial LibreHardwareMonitor, fonte indicada pelo projeto upstream; **o RT5 não baixa nem instala driver de kernel automaticamente**. Reinicie a aplicação depois da instalação. Driver de kernel é software privilegiado: use apenas a distribuição oficial e confirme a instalação no Windows.
3. A versão atual do RT5 declara `requireAdministrator` no manifesto e o Windows solicita consentimento UAC ao iniciar a partir de uma sessão não elevada. Se o usuário cancelar, o aplicativo não inicia. Caso o sensor continue indisponível após autorizar, verifique bloqueio/quarentena do driver e eventuais erros nos dados `Core (Tctl/Tdie)`, `CPU Die`/`Package` e `Ryzen SMU` do relatório nativo.
4. Se continuar sem um sensor térmico válido, mantenha **Indisponível** e use o dump para decidir se há uma limitação do provider/firmware ou se outro sensor é publicado. Não substitua por temperatura da placa-mãe, estimativa ou valor do Ryzen Master obtido por outro meio.

## Correção aplicada e testes

A política nova converte a leitura zero do sensor AMD em indisponível para evitar apresentar o sentinel de falha do provider como temperatura real. Se houver um sensor AMD conhecido válido no mesmo hardware (por exemplo `CPU Package` ou `CPU Die`), ele pode ser escolhido de acordo com a prioridade; quando não houver, retorna `null`, que a UI imprime como **Indisponível**.

Foram acrescentados testes para zero em Tctl/Tdie, leitura real positiva, fallback para package, sensor de tipo incorreto, ausência/NaN/nome desconhecido e comparação sem distinção de caixa. A suíte completa contém 18 casos de alternância/temperatura AMD.
