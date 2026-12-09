# Regular luminosidade do monitor por software

App para Windows que controla o brilho de **todos os monitores** do computador, com um ícone que pode ser fixado na barra de tarefas.

![ícone](brilho.ico)

## O que ele faz

- **Brilho real via DDC/CI**: em monitores que aceitam DDC/CI, muda o brilho de verdade (a luz de fundo).
- **Camada escura**: em monitores que não aceitam DDC/CI, escurece a imagem com uma camada preta transparente por cima. O mouse e os cliques passam por ela normalmente.
- **Extra escuro (abaixo de 0%)**: os controles vão de −100 a 100. Abaixo de 0, o monitor fica no brilho mínimo e ainda ganha a camada preta, para ficar mais escuro do que o próprio monitor permite.
- **Modo automático por horário**: 100% de dia, descendo até 15% à noite, com transição suave no amanhecer (6h–8h) e no anoitecer (17h30–19h30).
- **Botões rápidos**: Escuro máx., Brilho 0, Auto e 100%.
- **Controle por monitor**: um controle para todos e um para cada monitor, com o nome do modelo (lido do EDID).
- **Inicia com o Windows** (opcional) e guarda a última configuração.

## Como instalar

Não precisa instalar nada: o Windows já vem com o compilador C# do .NET Framework 4.

1. Baixe esta pasta (Code → Download ZIP) e extraia.
2. Dê dois cliques em **`compilar.bat`**. Ele gera o `Brilho.exe`, cria atalhos no Menu Iniciar e na Área de Trabalho e abre o app.
3. Clique com o botão direito no ícone de sol na barra de tarefas → **Fixar na barra de tarefas**.

## Como usar

- Clique no ícone para abrir ou esconder a janela de controles.
- O **X** só minimiza: o app continua controlando o brilho. Para fechar de vez, use **Sair**.
- Se um monitor aparecer com "(camada)", ele não aceita DDC/CI. Em muitos monitores dá para ligar o **DDC/CI** no menu dos botões do próprio monitor; aí o brilho real passa a funcionar.

## Configuração

Os horários e níveis do modo automático ficam no começo da classe `App` em `Brilho.cs`:

```csharp
const int BRILHO_DIA = 100, BRILHO_NOITE = 15;
const double AMANHECER_INI = 6.0, AMANHECER_FIM = 8.0, ANOITECER_INI = 17.5, ANOITECER_FIM = 19.5;
const double ESCURO_MAX_CAMADA = 0.85; // escuridão da camada no brilho 0 (monitor sem DDC/CI)
const double ESCURO_EXTRA_MAX = 0.92;  // escuridão máxima no extra escuro (−100)
```

Depois de editar, rode `compilar.bat` de novo.

## Como funciona

A explicação completa, com o histórico de como o app foi construído e testado, está em **[COMO_FUNCIONA.md](COMO_FUNCIONA.md)**. Resumo:


- **DDC/CI** pela `dxva2.dll` (`SetMonitorBrightness`, com `SetVCPFeature` no código VCP `0x10` como alternativa).
- **Camada escura**: janela sem borda, preta, sempre no topo, semitransparente e "clicável através" (`WS_EX_LAYERED | WS_EX_TRANSPARENT`).
- O estado fica em `%APPDATA%\BrilhoControlador\estado.txt`, e a inicialização automática fica na chave `HKCU\...\Run`.
