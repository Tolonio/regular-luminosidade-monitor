# Como funciona e como foi feito

Este documento explica o funcionamento do app **Brilho** e o caminho percorrido para chegar nele: o que foi testado, o que deu errado e por que cada decisão foi tomada.

## O problema

O Windows só ajusta o brilho sozinho em telas internas (notebooks e computadores tudo-em-um), pela interface WMI `WmiMonitorBrightness`. Em um **desktop com monitores externos**, esse caminho não existe. O brilho normalmente só muda pelos botões do próprio monitor.

O computador usado tem dois monitores:

| Posição  | Modelo      | Aceita DDC/CI? |
|----------|-------------|----------------|
| Esquerda | LG FULL HD  | Sim            |
| Direita  | M2380A      | Não            |

## Os dois métodos de escurecer

### 1. Brilho real por DDC/CI

O cabo de vídeo (HDMI/DisplayPort) tem, além da imagem, um canal de dados pequeno chamado **DDC/CI** (Display Data Channel / Command Interface). Por ele o computador envia comandos ao monitor, como "brilho = 30".

O app usa a biblioteca do Windows `dxva2.dll`:

1. `EnumDisplayMonitors`: lista as telas.
2. `GetPhysicalMonitorsFromHMONITOR`: pega o monitor físico de cada tela.
3. `GetMonitorBrightness` / `SetMonitorBrightness`: lê e ajusta o brilho, respeitando o mínimo e o máximo que o monitor informa.
4. Se o passo 3 falhar, tenta `GetVCPFeatureAndVCPFeatureReply` / `SetVCPFeature` com o código **VCP `0x10`**, que é o código padrão de brilho no protocolo MCCS.

O DDC/CI às vezes não responde de primeira, então cada comando é tentado até 3 vezes. Esse método muda a **luz de fundo** de verdade.

### 2. Camada escura (para monitores sem DDC/CI)

Quando o monitor não responde ao DDC/CI, o app cria uma **janela preta semitransparente** do tamanho exato daquela tela, com os estilos:

- `WS_EX_LAYERED`: permite transparência (opacidade de 0 a 1).
- `WS_EX_TRANSPARENT`: o mouse e os cliques passam através dela.
- `WS_EX_TOPMOST`: fica sempre por cima.
- `WS_EX_TOOLWINDOW` + `WS_EX_NOACTIVATE`: não aparece na barra de tarefas e nunca rouba o foco.

O brilho real não muda, mas a imagem escurece. Do 100% ao 0%, a opacidade vai de 0 a 0,85.

### 3. Extra escuro (abaixo de 0%)

Os controles vão de **−100 a 100**. Abaixo de 0, o app soma os dois métodos:

- no monitor com DDC/CI: brilho real no mínimo **+** camada preta, até 92% de opacidade no −100;
- no monitor sem DDC/CI: a camada passa de 85% para até 92%.

Assim dá para ficar mais escuro do que o próprio monitor permite.

## Modo automático

Um desktop não tem sensor de luz ambiente, então o modo automático segue o **relógio**:

```
 100% ┤        ┌──────────────────┐
      │       /                    \
  15% ┼──────┘                      └──────
      0h    6h  8h            17h30 19h30   24h
```

- Noite: 15%. Dia: 100%.
- No amanhecer (6h–8h) e no anoitecer (17h30–19h30), o brilho varia em linha reta entre os dois valores.
- A cada 60 s o app recalcula e reaplica o brilho. Isso também recupera um monitor que desligou e voltou no brilho errado.

## Estrutura do app (`Brilho.cs`)

| Parte          | O que faz |
|----------------|-----------|
| `Nat`          | Declarações das funções nativas (`user32.dll`, `dxva2.dll`) e as rotinas `TemDdc` / `SetDdc` com tentativas. |
| `Camada`       | A janela preta transparente e "clicável através". |
| `Mon`          | Dados de cada monitor: retângulo na área de trabalho, nome, handles físicos, se tem DDC/CI, nível atual. |
| `App.Enumera`  | Lista os monitores, ordena da esquerda para a direita, lê o nome do modelo e testa o DDC/CI. |
| `App.Aplica`   | Decide, para cada monitor, quanto vai por DDC/CI e quanto vai pela camada. |
| `Trabalhador`  | Thread de fundo que envia os comandos DDC/CI, que são lentos. Ela envia só o último valor pedido, para o controle não travar enquanto é arrastado. |
| Interface      | Botões (Escuro máx., Brilho 0, Auto, 100%), um controle para todos e um por monitor, ícone na bandeja. |

Outros detalhes:

- **Nome dos monitores**: o app pega o ID de hardware com `EnumDisplayDevices` (ex.: `GSM57EE`) e cruza com `WmiMonitorID` (WMI `root\wmi`), que traz o nome gravado no EDID do monitor ("LG FULL HD", "M2380A").
- **Uma cópia só**: um `Mutex` com nome impede abrir duas vezes. Abrir de novo só mostra a janela que já existe (via `EventWaitHandle`).
- **X minimiza**: fechar a janela tiraria a camada e pararia o modo automático, então o X só minimiza. Para encerrar, use **Sair**.
- **Estado salvo** em `%APPDATA%\BrilhoControlador\estado.txt` (modo e nível de cada monitor).
- **Iniciar com o Windows** pela chave `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, com `/min` para abrir minimizado.
- **Monitor conectado ou desconectado**: o evento `SystemEvents.DisplaySettingsChanged` refaz a lista de monitores.

## Compilação

O app é **C# com Windows Forms** e é compilado com o `csc.exe` que **já vem em todo Windows** (.NET Framework 4, em `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\`). Não é preciso instalar Visual Studio nem SDK.

O `compilar.bat`:

1. fecha o `Brilho.exe`, se estiver aberto;
2. compila o `Brilho.cs` com o ícone `brilho.ico` e as referências `System.Management`, `System.Windows.Forms` e `System.Drawing`;
3. cria atalhos no Menu Iniciar e na Área de Trabalho;
4. abre o app.

Por ser uma janela normal, o app aparece na barra de tarefas e pode ser fixado lá.

## Como foi feito (histórico)

O desenvolvimento foi feito com o Claude controlando o computador remotamente: ele escreveu os arquivos na pasta `Documentos\BrilhoAuto` e abriu os scripts pelo Explorador de Arquivos.

1. **Diagnóstico.** Um script PowerShell (`teste.ps1`) verificou os caminhos possíveis:
   - WMI → `Sem suporte` (confirmou que são monitores externos);
   - DDC/CI → testado nos dois monitores;
   - webcam (`DV20 USB CAMERA`) → existe, mas não foi usada como sensor de luz.
2. **Versão 1: script PowerShell na bandeja** (`BrilhoAuto.ps1`). Modo automático por horário e Brilho 0, via WMI e DDC/CI, com o código C# embutido por `Add-Type`. O log mostrou `DDC/CI(1)`: **só o LG obedecia**.
3. **Problema do LG piscando.** Num momento, o LG passou a apagar e voltar com tons azulados. O log mostrou que o script ainda nem tinha rodado nessa hora, então a causa era sinal de vídeo (cabo, porta ou placa de vídeo), e não o app.
4. **Versão 2: os dois monitores.** Mais um método de DDC/CI (`SetVCPFeature 0x10`) e novas tentativas. Para o M2380A, que continuou sem responder, entrou a **camada escura**. O log confirmou:
   ```
   Brilho 0% via DDC/CI(1), camada(1) -> LG: DDC ok | M2380A: DDC falhou
   ```
   Também foram criados atalhos `.vbs`, que passavam ordens ao app por um arquivo `comando.txt`.
5. **Versão 3: app de verdade** (`Brilho.exe`). O script virou um programa C# compilado, com janela de controles, ícone próprio e possibilidade de fixar na barra de tarefas. Ao abrir, ele fecha a versão PowerShell antiga e tira ela da inicialização.
6. **Extra escuro.** A faixa dos controles foi estendida para abaixo de 0, somando brilho mínimo e camada, para o LG ficar mais escuro do que o mínimo dele. Foi criado o botão **Escuro máx.**

## Limitações

- A camada escura não muda o brilho real: ela escurece a imagem, mas o preto continua com a luz de fundo ligada.
- Jogos em **tela cheia exclusiva** podem ficar por cima da camada.
- Alguns monitores só aceitam DDC/CI se a opção estiver ligada no menu dos botões; outros não suportam de jeito nenhum.
- O app reaplica o DDC/CI a cada minuto; em monitores muito lentos isso pode aparecer como um ajuste rápido de brilho.
