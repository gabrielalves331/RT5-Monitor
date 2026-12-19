# Arquitetura — RT5 Monitor (etapa 01)

## Limites desta etapa

A solução estabelece o aplicativo Windows e a aquisição de telemetria; não implementa comunicação com o First Player RT5. O contrato `Executador.Display.IDisplayTransport` e o modelo `DisplayFrame` são a fronteira para uma etapa posterior, depois da investigação do protocolo. Não há porta, transporte, pacote ou protocolo presumido.

## Módulos

- **Executador.Core**: modelos sem dependência de UI, contratos de hardware/preferências e `IndicatorModeController`, uma instância independente por CPU e GPU.
- **Executador.Hardware**: provedor LibreHardwareMonitor e adaptadores explícitos AMD, NVIDIA e Intel. O adaptador só trata os tipos de hardware reconhecidos pelo provedor.
- **Executador.Infrastructure**: grava/carrega preferências locais JSON em `%LOCALAPPDATA%/RT5-Monitor/settings.json`, com substituição atômica do arquivo.
- **Executador.Display**: formato de frame e interface de transporte futuro; não contém implementação de I/O.
- **Executador.App**: dashboard WPF, composição das dependências, atualização periódica e comandos de configuração.
- **Executador.Core.Tests**: testes determinísticos da lógica de alternância, sem hardware real.

## Fluxo

`LibreHardwareMonitorService` consulta sensores expostos pelo hardware/driver e produz um `HardwareSnapshot`. Uma métrica ausente permanece `null`; a UI a mostra como “Indisponível”. A camada de domínio seleciona, separadamente por componente, se o valor destacado é temperatura ou utilização. Uma futura integração poderá converter o estado para `DisplayFrame` e chamar `IDisplayTransport`, mas essa implementação permanece deliberadamente fora do escopo.

## Alternância

Por padrão, CPU e GPU iniciam com alternância automática desativada e modo fixo Temperatura. Com a alternância ativada, utilização estritamente abaixo de 30% solicita Temperatura; estritamente acima de 70% solicita Desempenho. Os limites inclusivos e a faixa entre eles mantêm o modo atual e cancelam uma condição pendente. A condição deve continuar válida por 5 segundos. Limites, janela estável e intervalo de leitura ficam em preferências/configuração, permitindo personalização futura.

## Considerações

- A biblioteca não cria sensores: acesso térmico e de utilização varia por fabricante, modelo, driver e permissões do Windows.
- Leitura indisponível não é convertida em zero nem em valor estimado.
- A primeira GPU reportada pelo provedor é usada no painel nesta etapa; enumeração/seleção de múltiplas GPUs pode ser adicionada depois.
- O provedor e a interface WPF são Windows; testes do domínio são portáveis.
