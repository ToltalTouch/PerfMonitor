# ⚡ PerfMonitor

Gerenciador de tarefas e monitor de hardware para **Windows**, desenvolvido em **C# (WPF / .NET 10)** com visual inspirado no **Gerenciador de Tarefas do Windows 11 (Fluent Dark)**.

Reúne em um único aplicativo gráficos de uso, temperatura e consumo em tempo real, ranking de processos por componente, janela suspensa sobreposta configurável, controlador de ventoinhas (estilo FanControl), inventário detalhado das peças do PC e gerenciador de drivers integrado ao Windows Update.

---

## ✨ Funcionalidades

### 🏠 Visão Geral (Página Principal)
- **Monitoramento unificado na mesma tela:** cards em tempo real de **CPU**, **GPU**, **Memória RAM**, **Disco** e **Rede** na parte superior e tabela de processos logo abaixo.
- **Divisor redimensionável com o mouse:** arraste a barra divisória horizontal para aumentar ou diminuir a área de processos conforme preferir.
- **Minimizar / Expandir processos:** recolha a lista de processos em um clique para dar mais espaço aos gráficos.
- **Identidade visual automática por marca:** detecta a fabricante da CPU e da GPU, aplicando a cor oficial e o logo vetorial correspondente:
  - **CPU:** Intel (azul) · AMD (vermelho)
  - **GPU:** NVIDIA (verde) · AMD (vermelho) · Intel (azul)

### 📊 Dashboard Detalhado
- Página dedicada com **gráficos separados e organizados por peça** (renderização atômica via `DrawingContext` sem flicker):
  - **CPU:** Uso (%), Temperatura (°C) e Consumo de Energia (W), além de núcleos físicos, threads e clock em tempo real.
  - **GPU:** Uso (%), Temperatura (**Core** e **Hotspot** separados), Memória VRAM (MB/GB e %) e Consumo (W), além de Clock da GPU, Clock da Memória e velocidade da ventoinha (% e RPM).
  - **Memória RAM:** Uso (% e GB usados/livres), Temperatura (°C quando suportado), quantidade de pentes/slots instalados e velocidade configurada (MHz).
  - **Disco:** Atividade (%), Temperatura (°C) e Transferência (Leitura e Escrita).
  - **Rede:** Download e Upload separados em tempo real.

### 📋 Processos e Ranking por Componente
- **Filtros de ranking** para ordenar rapidamente os programas que mais consomem por **CPU**, **Memória RAM**, **Disco**, **GPU** ou **Nome (A–Z)**.
- **Barra visual de impacto** proporcional ao filtro ativo.
- **Agrupamento por aplicativo** (soma automaticamente múltiplas instâncias, como navegadores), busca por nome ou PID, botão **Finalizar tarefa** e menu de contexto (*Finalizar tarefa*, *Abrir local do arquivo*, *Copiar PID*).

### 📌 Janela Suspensa (Overlay Sempre no Topo)
- Janela flutuante configurável que **sobrepõe outras janelas** (`Topmost` + reforço Win32 `HWND_TOPMOST`).
- Escolha em tempo real quais componentes exibir (**CPU**, **GPU**, **Memória RAM**, **Disco**, **Rede**).
- Opções de **exibir/ocultar temperaturas**, **layout vertical ou horizontal**, **controle de opacidade** e modo **Atravessar Cliques** (`WS_EX_TRANSPARENT`) para usar sobre jogos e vídeos.

### 🌀 Controlador de Fans (estilo FanControl)
- Detecta automaticamente todas as portas de ventoinhas disponíveis: **Placa-mãe** (chip Super I/O), **GPU** e **Controladores** dedicados.
- Três modos de operação por porta:
  - **Automático (BIOS/Driver):** devolve o controle padrão ao sistema.
  - **Manual:** slider de velocidade (`%`) e atalhos rápidos (`0%`, `30%`, `50%`, `75%`, `100%`).
  - **Curva por Temperatura:** ajusta a rotação dinamicamente conforme a temperatura de **CPU**, **GPU Core**, **GPU Hotspot**, **Disco** ou **Placa-mãe**.
- Suporte para renomear portas, restaurar tudo para automático em um clique, restaurar automático ao fechar o app e aplicar perfis salvos ao iniciar.

### 🖥️ Peças do PC (Inventário de Hardware)
- Identifica modelos e especificações detalhadas de **CPU** (soquete, cache L2/L3, núcleos/threads), **Placa-mãe e BIOS**, **GPU(s)** (com leitura de VRAM em 64 bits e driver), **cada pente de Memória RAM** (slot, capacidade, tipo DDR, frequência, fabricante e *Part Number*), **SSDs/HDs** (modelo, interface e firmware), **adaptadores de rede**, **dispositivos de áudio**, **monitores conectados** e **Sistema Operacional**.
- Botão **Copiar Resumo** para compartilhar a configuração completa do PC em texto formatado.

### 🔬 HWMonitor & CPU-Z
- **HWMonitor (Sensores):** árvore completa e expansível de todos os sensores de hardware (Temperaturas, Voltagens, Clocks, Energia em Watts, Ventoinhas RPM/PWM, Uso e Dados) com colunas ao vivo de **Valor Atual**, **Mínimo** e **Máximo**, filtros por tipo de sensor, busca instantânea, botão **Zerar Mín/Máx** e exportação de relatório.
- **CPU-Z (Especificações & SPD):** identificação detalhada da CPU (**Codinome/Microarquitetura**, Soquete, Família, Modelo, Stepping), detecção nativa de **instruções SIMD/ISA** (`SSE..AVX2`, `AVX-512`, `FMA3`, `AES-NI`, `BMI1/2`, `POPCNT`), **relógios e Vcore em tempo real** (Core Speed, Multiplicador, Bus Speed), hierarquia de **Caches L1/L2/L3**, **Mainboard/BIOS/Super I/O**, **Memory & Seletor de Slot SPD** (`PC3/PC4/PC5`, fabricante, *Part Number*, voltagem e canais) e **Graphics (GPU)**.

### 🔄 Drivers e Atualizações
- Lista todos os drivers instalados (`Win32_PnPSignedDriver`) com versão, data, fabricante, assinatura e filtros por categoria (**Vídeo, Rede, Áudio, Armazenamento, Sistema / Chipset, USB / Periféricos**).
- **Verificação, download e instalação automáticos** de drivers WHQL oficiais via **Windows Update Agent API** (`Microsoft.Update.Session`).
- Atalhos rápidos para os portais oficiais dos fabricantes detectados (NVIDIA, AMD, Intel, Gigabyte, ASUS, MSI, ASRock, etc.).

### ⚙️ Configurações, Temas, Zoom e Responsividade
- Menu lateral recolhível no estilo do Windows 11, com a aba **Configurações** fixada na base (tema, taxa de atualização, janela suspensa, zoom, privilégios e segurança das fans).
- **Modo Escuro, Modo Claro e Acompanhar o Windows:** detecta automaticamente o tema configurado no Windows (`AppsUseLightTheme`) e reage em tempo real quando o tema do sistema muda, incluindo a barra de título nativa (DWM) e todos os gráficos/dropdowns.
- **Adaptação dinâmica à resolução do monitor** (`SystemParameters.WorkArea`).
- **Zoom persistente** salvo automaticamente em `%LocalAppData%\PerfMonitor\settings.json` (ou ao lado do executável no modo Portable).

---

## ⌨️ Atalhos

| Atalho | Ação |
| --- | --- |
| `Ctrl` + Roda do Mouse | Aumentar / diminuir zoom da interface (5%) |
| `Ctrl` + `+` / `-` | Aumentar / diminuir zoom da interface (10%) |
| `Ctrl` + `0` | Restaurar zoom para `100%` |

---

## 🛠️ Tecnologias Utilizadas

- **C# / .NET 10** (`net10.0-windows`) com **WPF**
- [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (`0.9.6`) — leitura de sensores térmicos, clocks, consumo e controle PWM de ventoinhas
- `System.Management` (WMI / CIM) — inventário de peças, módulos de RAM, BIOS e drivers instalados
- `System.Diagnostics.PerformanceCounter` — métricas de CPU, Disco e GPU Engine por processo
- **Win32 / DWM / Windows Update Agent COM API** — `GlobalMemoryStatusEx`, `GetProcessIoCounters`, `SetWindowPos`, `DwmSetWindowAttribute` e `Microsoft.Update.Session`

---

## 📁 Estrutura do Projeto

```text
PerfMonitor/
├── Controls/
│   ├── BrandLogoControl.xaml(.cs)      # Logos vetoriais (Intel, AMD, NVIDIA)
│   └── RealtimeChartControl.xaml(.cs)  # Gráfico em tempo real via DrawingContext
├── Helpers/
│   ├── BrandHelper.cs                  # Detecção de marca e paleta de cores
│   └── NativeMethods.cs                # P/Invoke Win32 e DWM (Dark Title Bar, TopMost, I/O)
├── Models/
│   ├── ComponentFilter.cs              # Filtros de ranking de processos
│   ├── DriverModels.cs                 # Modelos de drivers instalados e atualizações
│   ├── FanChannelInfo.cs               # Modelo de portas de fan, modos e curvas
│   ├── HardwareSnapshot.cs             # Snapshot de telemetria de hardware
│   ├── OverlaySettings.cs              # Configurações persistentes (overlay, zoom, fans)
│   ├── ProcessUsageInfo.cs             # Métricas por processo / grupo
│   └── SystemInventory.cs              # Inventário completo das peças do PC
├── Services/
│   ├── DriverManagerService.cs         # WMI PnP Drivers + Windows Update Agent API
│   ├── HardwareMonitorService.cs       # Sensores, temperaturas e controle PWM de fans
│   ├── ProcessMonitorService.cs        # Coleta de CPU, RAM, Disco e GPU por processo
│   ├── SettingsService.cs              # Persistência JSON em %LocalAppData%\PerfMonitor
│   └── SystemInventoryService.cs       # Coleta detalhada de modelos de hardware
├── Views/
│   ├── DetailedDashboardView.xaml(.cs) # Aba Dashboard Detalhado (gráficos separados)
│   ├── DriversView.xaml(.cs)           # Aba Drivers e Atualizações
│   ├── FanControlView.xaml(.cs)        # Aba Controlador de Fans
│   ├── HardwareSpecsView.xaml(.cs)     # Aba Peças do PC
│   ├── OverlayWindow.xaml(.cs)         # Janela Suspensa Always-on-Top
│   └── SettingsView.xaml(.cs)          # Aba Configurações
├── App.xaml(.cs)                       # Tema Windows 11 Fluent Dark e estilos globais
├── MainWindow.xaml(.cs)                # Janela principal, menu lateral e Visão Geral
└── PerfMonitor.csproj
```

---

## 🚀 Como Compilar e Executar

### Pré-requisitos
- **Windows 10 (20H1+)** ou **Windows 11** (64 bits)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- *(Opcional, recomendado para sensores de CPU e fans da placa-mãe)* Executar em **Modo Administrador** (disponível em um clique dentro do próprio app) e possuir o driver assinado [PawnIO](https://pawnio.eu/) utilizado pelo `LibreHardwareMonitorLib 0.9.6+`.

### Executar em modo desenvolvimento
```powershell
git clone https://github.com/ToltalTouch/PerfMonitor.git
cd PerfMonitor
dotnet run
```

### Compilar em Release
```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\PerfMonitor.exe
```

### Gerar versão Portable (Windows x64 — executável único autocontido)
```powershell
.\publish-portable.ps1
```
Gera a pasta `dist\PerfMonitor-Portable-win-x64\` e o arquivo `dist\PerfMonitor-Portable-win-x64.zip` (não exige .NET instalado no PC de destino e salva o `settings.json` na mesma pasta graças ao arquivo `portable.flag`).

### 🐧 Versão Multiplataforma / Linux (Avalonia UI + `.AppImage` + Portable)
O projeto `PerfMonitor.Avalonia` utiliza **Avalonia UI** (`.NET 10`) e roda nativamente em **Linux (x64)** e **Windows (x64)** com leitura nativa de `/proc`, `/sys/class/hwmon` (sensores + controle PWM de fans), `/sys/devices/virtual/dmi`, `nvidia-smi` e suporte a tema automático (Escuro/Claro).

- **Executar no Linux / Windows:**
  ```bash
  dotnet run --project PerfMonitor.Avalonia/PerfMonitor.Avalonia.csproj
  ```
- **Gerar `.AppImage` e Portable `.tar.gz` no Linux:**
  ```bash
  chmod +x ./build-appimage.sh
  ./build-appimage.sh
  ```
  Gera `dist/PerfMonitor-x86_64.AppImage` e `dist/PerfMonitor-Portable-linux-x64.tar.gz`.
- **GitHub Actions:** o workflow `.github/workflows/release.yml` gera automaticamente o **`.AppImage` (Linux)**, **Portable Linux (`.tar.gz`)** e **Portable Windows (`.zip`)** sob demanda (*Run workflow*) ou ao criar uma tag `v*`.

---

## 📝 Notas

- **Modo Administrador:** sensores da GPU costumam funcionar sem elevação, mas temperaturas da CPU, sensores da placa-mãe, controle das portas de fans da placa-mãe e instalação automática de drivers via Windows Update exigem privilégios de Administrador.
- **Segurança no controle de fans:** por padrão, o PerfMonitor restaura automaticamente todas as ventoinhas para o modo **Automático (BIOS/Driver)** ao ser fechado (opção configurável em **Configurações** ou na própria aba **Controle de Fans**).
