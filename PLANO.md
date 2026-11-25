# Plano — App de bandeja para Bluetooth e áudio (Windows 11)

> Nome do projeto: a definir (evitar nomes que lembrem marcas, ex.: nada de "Bluetooth" no nome).

## 1. Visão

App de bandeja para Windows 11 que junta, num clique, o que hoje fica espalhado pelas Configurações:

- bateria dos dispositivos Bluetooth;
- conectar e desconectar sem precisar esquecer o dispositivo;
- trocar a saída e o microfone padrão;
- limpar dispositivos antigos.

## 2. Escopo da v1

1. **Áudio:** trocar saída e microfone padrão pelo painel e por atalho de teclado global. A lista atualiza sozinha quando um dispositivo entra ou sai.
2. **Bluetooth:** listar os pareados com estado (conectado/pareado), conectar e desconectar sem esquecer.
3. **Bateria:** nível por dispositivo nos ícones da bandeja e aviso quando ficar abaixo de um limite configurável.
4. **Limpeza:** listar dispositivos de áudio fantasmas e pareamentos antigos (com data de "visto pela última vez") e remover com confirmação.

**Fora da v1:** faixa encaixada na barra de tarefas (opção B), perfis ("modo jogo" troca tudo de uma vez), volume por aplicativo, macOS/Linux.

## 3. Interface

O Windows 11 removeu o recurso de colocar uma faixa própria dentro da barra de tarefas. Opções:

| Opção | Como fica | Risco |
|---|---|---|
| **A. Ícones na bandeja desenhados pelo app** (v1) | Um ícone por dispositivo escolhido, com símbolo + bateria (🎧 80). Clicou, abre o painel. | Baixo. API oficial. |
| **B. Faixa encaixada na barra de tarefas** (v2, experimental) | Faixa "colada" na barra, como o TrafficMonitor faz. | Alto. Pode quebrar a cada atualização do Windows. |

```
Barra de tarefas:   ... [🎧 80] [🎮 45] [🖱 90]  🔊 📶 12:30

Clicou → painel abre acima:
┌───────────────────────────────────┐
│ Saída        [Fone Edifier     ▾] │
│ Microfone    [Fifine           ▾] │
├───────────────────────────────────┤
│ 🎧 Fone       80%  ● conectado [⏏]│
│ 🎮 Controle   45%  ● conectado [⏏]│
│ 🖱 Mouse      90%  ● conectado    │
│ 🔈 Caixa BT    —   ○ pareado   [⟳]│
├───────────────────────────────────┤
│ 🧹 Limpar dispositivos antigos (3)│
│ ⚙ Configurações                   │
└───────────────────────────────────┘
```

## 4. Como cada funcionalidade funciona por baixo

| Funcionalidade | Abordagem | Risco |
|---|---|---|
| Listar áudio e reagir a mudanças | Core Audio (`IMMDeviceEnumerator` + `IMMNotificationClient`) | Baixo |
| Definir o padrão | `IPolicyConfig` (COM sem documentação). Definir os três papéis: console, multimídia e comunicação. | Médio |
| Atalho global | `RegisterHotKey` | Baixo |
| Listar pareados e estado | `DeviceWatcher` do WinRT filtrando pareados + `System.Devices.Aep.IsConnected` | Baixo |
| **Conectar/desconectar áudio BT** | `KSPROPERTY_ONESHOT_RECONNECT` / `DISCONNECT` no driver de áudio do dispositivo (abordagem do ToothTray) | Alto, mas é o coração do app |
| Desconectar controle/mouse | `IOCTL_BTH_DISCONNECT_DEVICE`. Para conectar, normalmente o próprio dispositivo inicia (apertar botão nele). | Médio |
| Bateria de fones | Propriedade de bateria do dispositivo (`{104EA319-6EE2-4701-BD47-8DDBF425BBE5}`, pid 2). Confirmar no M0. | Médio |
| Bateria de mouse/teclado BLE | Serviço de bateria GATT (0x180F) | Médio |
| Bateria do controle Xbox | `Windows.Gaming.Input` → `TryGetBatteryReport()` | Baixo |
| Bateria do DualSense | Ler e interpretar os relatórios HID | Médio (prioridade baixa) |
| Achar dispositivos fantasmas | SetupAPI incluindo dispositivos ausentes + `DEVPKEY_Device_LastArrivalDate` | Baixo |
| Remover | `CM_Uninstall_DevNode` e `BluetoothRemoveDevice`, **em processo separado com admin** | Médio |

**Projetos parecidos para estudar** (conferir a licença antes de copiar qualquer trecho):

- ToothTray — conexão de áudio BT
- EarTrumpet — painel e áudio
- SoundSwitch — atalhos de troca de áudio
- TrafficMonitor — referência para a opção B

## 5. Arquitetura

```
src/
  App.Core/            → modelos (Device, BatteryLevel, AudioEndpoint), interfaces
                         (IAudioService, IBluetoothService, IBatteryProvider), regras
  App.Windows/         → chamadas nativas: Core Audio, KS, SetupAPI, WinRT
                         (Win32 gerado pelo CsWin32, sem P/Invoke escrito à mão)
  App.Elevated/        → executável pequeno, roda como admin só ao remover algo
  App.UI/              → WinUI 3 + H.NotifyIcon, MVVM (CommunityToolkit.Mvvm)
tests/
  App.Core.Tests/      → regras com implementações falsas dos serviços
  App.Windows.Tests/   → testes que exigem hardware real (marcados, fora do CI)
```

**Stack:** C# / .NET 10 (LTS), WinUI 3 (ou WPF, se WinUI atrapalhar), H.NotifyIcon, CommunityToolkit.Mvvm, CsWin32, xUnit, Serilog.

**Decisões:**

- **O app principal nunca roda como admin.** A limpeza chama o `App.Elevated`, o Windows pede permissão (UAC) e ele recebe só os IDs do que deve remover.
- **Toda a bateria passa por uma interface só** (`IBatteryProvider`), com uma implementação por tipo (fone, BLE, Xbox, DualSense). Suportar um tipo novo = criar uma classe nova.
- **Validar antes de executar:** `CanRemove(device)` devolve o motivo se não puder; `Remove(device)` executa.
- **Falhas visíveis:** se a troca de áudio der erro, aparece notificação. Nunca falhar em silêncio.

## 6. Qualidade

- **Logs e erros:** Serilog em arquivo + Sentry opcional (opt-in) para erros e travamentos.
- **Testes:** xUnit no Core; serviços do Windows atrás de interfaces para testar com implementações falsas.
- **CI:** GitHub Actions no `windows-latest`: compilar, testar e gerar release quando criar uma tag.
- **Configurações:** JSON em `%AppData%`, iniciar com o Windows, instância única, português e inglês.

## 7. Distribuição (sem precisar rodar o projeto)

### Fluxo

```
código → dotnet publish → Setup.exe → instalado → abre sozinho com o Windows
```

1. **Executável:** `dotnet publish` em modo *self-contained* (o .NET vai junto; quem instala não precisa de nada).
2. **Instalador:** Velopack gera um `Setup.exe` que:
   - instala em `%LocalAppData%`, sem pedir admin;
   - cria atalho no Menu Iniciar e desinstalador em "Adicionar ou remover programas";
   - atualiza sozinho quando houver versão nova.
3. **Iniciar com o Windows:** entrada em `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, controlada pela opção "Iniciar com o Windows".
4. **Versões:** criar tag (`v1.0.0`) → GitHub Actions compila, gera o instalador e cria a release. O app instalado busca atualizações ali.
5. **winget:** PR com o manifesto no repositório `microsoft/winget-pkgs` → `winget install <nome>`.

Só para uso próprio, os passos 1 a 3 bastam.

### Custos

| Item | Custo |
|---|---|
| .NET, WinUI 3, Visual Studio Community, Velopack | Grátis |
| Repositório público + GitHub Actions | Grátis (repo público) |
| Releases no GitHub | Grátis |
| winget | Grátis |
| Assinatura de código | Opcional (abaixo) |

### Assinatura de código

Sem assinatura, o instalador mostra "O Windows protegeu o computador" (SmartScreen) e o usuário precisa clicar em *Mais informações → Executar assim mesmo*. Não afeta o uso próprio.

Opções (confirmar preços e regras na hora, mudam com frequência):

| Opção | Custo | Observação |
|---|---|---|
| Não assinar | Grátis | Explicar o aviso no README |
| SignPath Foundation | Grátis para open source | Precisa candidatura e aprovação; costumam pedir projeto já ativo |
| Microsoft Store | Conta individual passou a ser grátis | A loja assina; app passa por revisão |
| Azure Trusted Signing | ~US$ 10/mês | Verificar se já aceita pessoa física no Brasil |
| Certificado OV tradicional | ~US$ 200–400/ano | Exige token físico/HSM; não compensa |

**Decisão:** v1 sem assinatura (Velopack + GitHub Releases + winget, custo zero). Com alguns usuários: candidatar ao SignPath e/ou publicar também na Microsoft Store.

## 8. Marcos (cada um ~1–2 semanas de noites)

| Marco | Entrega | Pronto quando |
|---|---|---|
| **M0: Protótipo** | App de linha de comando testando as partes arriscadas nos 4 dispositivos (fone, controle, mouse/teclado, caixa): conexão de áudio, `IPolicyConfig`, cada fonte de bateria | Tabela no README com o que funcionou em cada dispositivo |
| **M1: Bandeja + áudio** | Ícone na bandeja, painel, troca de saída/microfone, atalho | Uso diário no lugar das Configurações |
| **M2: Bluetooth** | Lista de pareados, conectar/desconectar | Fone e caixa conectam e desconectam pelo painel |
| **M3: Bateria** | Ícones por dispositivo com bateria + aviso de bateria baixa | Os 4 dispositivos mostram bateria (ou "—" se não informam) |
| **M4: Limpeza** | Lista de fantasmas + remoção com admin | Remove um dispositivo antigo de verdade, com confirmação |
| **M5: Lançamento** | Velopack, CI de release, iniciar com o Windows, manifesto winget, README com GIF | `winget install` funciona numa máquina limpa |

Começar pelo **M0**: ele diz se o plano se sustenta.

## 9. Riscos

| Risco | Plano |
|---|---|
| API sem documentação muda numa atualização do Windows | Isolada no `App.Windows`, coberta por testes de hardware, falha mostrando erro |
| Dispositivo não informa bateria | Mostrar "—" e documentar quais funcionam |
| SmartScreen assusta quem instala | SignPath / Store, ou explicar o aviso no README |
| Perder o interesse no meio | Marcos usáveis sozinhos: depois do M1 o app já é útil todo dia |

## 10. Como entra no CV

> **[Nome]**: Windows 11 tray app for Bluetooth battery, connection, and audio device management. C#/.NET 10, WinUI 3, Win32/COM interop (Core Audio, Kernel Streaming, SetupAPI), privilege-separated elevation, CI/CD with auto-updates via winget. *N users / ★ stars.*
