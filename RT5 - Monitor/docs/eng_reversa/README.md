# Investigação do visor — pendente

Nenhuma investigação do protocolo foi realizada nesta etapa. Nenhuma comunicação física ou de software com o visor foi implementada.

Na etapa autorizada para protocolo, a investigação deverá identificar, antes de qualquer implementação:

1. interfaces físicas e conexão usadas pelo gabinete/visor;
2. comportamento observável do software oficial, se disponível;
3. formato, enquadramento, sincronização e validação dos dados;
4. limites de atualização, recuperação de erro e segurança elétrica/operacional;
5. resultados reproduzíveis em capturas e testes com documentação da evidência.

Até essa análise, `Executador.Display.IDisplayTransport` e `DisplayFrame` são apenas contratos internos. Não existem valores fictícios de porta, baud rate, protocolo serial, comandos ou payload.
