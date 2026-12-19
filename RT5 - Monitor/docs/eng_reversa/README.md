# Protocolo do visor 1st Player RT5 — engenharia reversa

Protocolo extraído por análise estática (IL/.NET) do software oficial `1ST PC Monitoring.exe` e da biblioteca `CyUSB.dll`.

## 1. Interface física e identificação USB HID

- **Classe:** USB HID (`usbhid.sys`), sem driver proprietário obrigatório.
- **Vendor ID (VID):** `0x5131` (20785)
- **Product ID (PID):** `0x2007` (8199)
- **Envio:** Windows `WriteFile` sobre o handle HID aberto com `GENERIC_READ | GENERIC_WRITE` e `FILE_FLAG_OVERLAPPED`.
- **Report HID de saída:** tamanho `HIDP_CAPS.OutputReportByteLength` (tipicamente 65 bytes = `report[0]` com `ReportID` obtido via `HidP_GetButtonCaps`/`HidP_GetValueCaps` + 64 bytes de payload em `report[1..64]`).
- **Cadência:** no aplicativo original (`Thread_Send`), um pacote é enviado a cada 200 ms. No `RT5 Monitor`, o envio ocorre imediatamente ao atualizar sensores/modos e com heartbeat a cada 250 ms.

## 2. Estrutura do pacote de 64 bytes (`SendData2`)

| Offset | Tamanho | Conteúdo |
| --- | --- | --- |
| `0` | 1 byte | Contador sequencial (`0..255` com wrap-around) |
| `1` | 1 byte | `0x00` em operação normal; `0x0F` no pacote de encerramento (`frmMain_FormClosing`) |
| `2` | 1 byte | `0x02` (tipo de frame de telemetria) |
| `3..23` | 21 bytes | `0x00` |
| `24..39` | 16 bytes | Bloco legado `TM1721_show1` (constante `FD 08 08 08 FD 08 DD 0F D0 DF 8F 00 00 00 00 00`) |
| `40..55` | 16 bytes | Buffer de segmentos `TM1721_show4` exibido no visor RT5 (CPU + GPU) |
| `56..63` | 8 bytes | `0x00` |

## 3. Mapa de segmentos TM1721 (`payload[40..55]`)

Os bits da esquerda (**CPU**) e da direita (**GPU**) são totalmente disjuntos, permitindo combinar modos independentes (por exemplo, CPU em °C e GPU em % simultaneamente):

- **Bytes pares (`0, 2, 4, 6, 8, 10, 12`)**:
  - Bit `0x01`: centena CPU (`smgl3`) — segmentos `(a=0, b=2, c=12, d=10, e=8, f=4, g=6)`
  - Bit `0x02`: dezena CPU (`smgl2`) — segmentos `(a=12, b=4, c=2, d=6, e=0, f=10, g=8)`
  - Bit `0x04`: unidade CPU (`smgl1`) — segmentos `(a=2, b=10, c=4, d=12, e=8, f=0, g=6)`
  - Bit `0x08`: centena GPU (`smgr3`) — segmentos `(a=10, b=0, c=6, d=8, e=4, f=12, g=2)`
  - Bit `0x10`: dezena GPU (`smgr2`) — segmentos `(a=4, b=2, c=12, d=8, e=10, f=0, g=6)`
  - Bit `0x20`: unidade GPU (`smgr1`) — segmentos `(a=8, b=10, c=2, d=4, e=0, f=12, g=6)`
  - Bit `0x40`: barra de nível CPU (7 dos 10 segmentos)
  - Bit `0x80`: barra de nível GPU (7 dos 10 segmentos)
- **Bytes ímpares de CPU (`1, 3, 5`)**:
  - Ícone CPU: `[1] |= 0x04`
  - Unidade °C: `[5] |= 0x02` | °F: `[3] |= 0x02` | %: `[5] |= 0x04`, `[3] |= 0x04`, `[1] |= 0x02`
  - Barras 5, 6 e 7: `[1] |= 0x01`, `[5] |= 0x01`, `[3] |= 0x01`
- **Bytes ímpares de GPU (`7, 9, 11`)**:
  - Ícone GPU: `[11] |= 0x04`
  - Unidade °C: `[7] |= 0x02` | °F: `[9] |= 0x02` | %: `[9] |= 0x04`, `[7] |= 0x04`, `[11] |= 0x02`
  - Barras 1, 2 e 6: `[9] |= 0x01`, `[11] |= 0x01`, `[7] |= 0x01`

## 4. Validação

Todos os vetores de referência capturados diretamente da execução dos métodos originais (`TM1721_show1` e `TM1721_show4`) são verificados byte a byte em `tests/Executador.Core.Tests/Rt5PacketEncoderTests.cs`.
