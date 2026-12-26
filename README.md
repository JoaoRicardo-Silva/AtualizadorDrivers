# Atualizador de Drivers

Aplicativo desktop para Windows que descobre e instala **atualizações de drivers** usando o
**Windows Update / Microsoft Update** — a fonte oficial da Microsoft, com drivers assinados.
Interface no estilo do Driver Booster: lista de drivers, status por item, barra de progresso,
botão **Atualizar tudo** e checkbox para **criar ponto de restauração** antes de instalar.

> Não usa banco de drivers próprio nem catálogo pago. Tudo vem do Windows Update Agent (WUAPI),
> a mesma API que o Windows usa em *Configurações → Windows Update*.

---

## 1. Requisitos

| Item | Versão |
|---|---|
| Windows | 10 ou 11 (x64) |
| .NET | SDK 8.0 (para compilar) · runtime `Microsoft.WindowsDesktop.App 8.x` (para rodar) |
| Permissão | Administrador (o app pede elevação via UAC) |
| Serviços | `Windows Update` (`wuauserv`) em execução · `System Restore` para o ponto de restauração |

Instalar o SDK, se ainda não tiver:

```powershell
winget install Microsoft.DotNet.SDK.8
```

---

## 2. Compilar e rodar

```powershell
# na pasta do projeto
.\build.ps1          # compila em Release
.\run.ps1            # compila (se preciso) e abre com UAC
```

Ou direto com o dotnet:

```powershell
dotnet build AtualizadorDrivers.sln -c Release
.\src\AtualizadorDrivers\bin\Release\net8.0-windows\AtualizadorDrivers.exe
```

Gerar um **.exe único** que roda sem .NET instalado (para levar a outro PC):

```powershell
.\build.ps1 -SelfContained
# saída: .\publish\AtualizadorDrivers.exe
```

Também é possível abrir `AtualizadorDrivers.sln` no Visual Studio 2022 e rodar com F5.

---

## 3. Como usar

1. Abra o app (aceite o UAC).
2. Clique em **Verificar atualizações** — ele consulta o Microsoft Update e, se indisponível,
   cai automaticamente para o Windows Update padrão.
3. Revise a lista. Cada linha mostra classe, fabricante, versão, data, tamanho e se exige reinício.
   Marque/desmarque o que quiser (tudo vem marcado).
4. Deixe marcado **Criar ponto de restauração antes de instalar** (recomendado) e
   **Backup dos drivers atuais**.
5. Clique em **Atualizar tudo** (ou **Atualizar selecionados**). O progresso aparece por item.
6. Se algum driver exigir reinício, o app pergunta se quer reiniciar agora.
7. A aba **Drivers instalados** lista todos os drivers do PC (WMI `Win32_PnPSignedDriver`),
   com busca por nome, classe, versão, INF ou fabricante.

---

## 4. Segurança

- **Ponto de restauração**: criado via `SRSetRestorePointW` (`srclient.dll`) com o tipo
  `DEVICE_DRIVER_INSTALL`. O app habilita a Proteção do Sistema no disco do Windows se estiver
  desligada e zera temporariamente o limite de 1 ponto a cada 24 h
  (`SystemRestorePointCreationFrequency`), restaurando o valor original ao final.
  Se o ponto falhar, o app **pergunta** antes de continuar.
- **Backup de drivers**: `pnputil /export-driver *` para
  `%ProgramData%\AtualizadorDrivers\Backups\drivers-AAAAMMDD-HHMMSS`.
- **Drivers assinados**: só entram pacotes publicados no Windows Update, que já passaram pela
  validação de assinatura da Microsoft.
- **Um driver por vez**: download e instalação são sequenciais, então uma falha não derruba o lote.
- **Log**: `%ProgramData%\AtualizadorDrivers\logs\atualizador-AAAAMMDD.log`.

Para reverter um driver problemático: *Gerenciador de Dispositivos → propriedades do dispositivo →
Driver → Reverter driver*, ou *Restauração do Sistema* usando o ponto criado pelo app.

---

## 5. Estrutura

```
AtualizadorDrivers.sln
build.ps1 / run.ps1
src/AtualizadorDrivers/
  app.manifest                     elevação (requireAdministrator) + DPI
  App.xaml(.cs)                    inicialização e tratamento global de erros
  MainWindow.xaml(.cs)             janela: lista, progresso, log, abas
  Themes/Styles.xaml               tema escuro (cores, botões, grid, abas)
  Models/
    DriverUpdate.cs                atualização de driver + estado/progresso
    InstalledDriver.cs             driver já instalado (inventário)
  Services/
    WindowsUpdateService.cs        WUAPI: busca, download, instalação
    RestorePointService.cs         ponto de restauração (srclient.dll)
    DriverBackupService.cs         exportação via pnputil
    DriverInventoryService.cs      inventário via WMI
    LogService.cs                  log em memória + arquivo
    ProcessRunner.cs               execução de pnputil/powershell
    ElevationHelper.cs             checagem de admin e resumo da máquina
  ViewModels/
    MainViewModel.cs               orquestra varredura, atualização, backup
    RelayCommand.cs                comandos sync/async
    ObservableObject.cs            INotifyPropertyChanged
  Converters/StateToBrushConverter.cs
```

---

## 6. Limites conhecidos

- **Fonte única**: apenas Windows Update / Microsoft Update. Drivers que o fabricante publica
  só no site próprio (ex.: painel NVIDIA, AMD Adrenalin) **não** aparecem aqui. A arquitetura
  permite adicionar outros provedores em `Services/` implementando a mesma interface de busca.
- **Microsoft Update** pode responder `0x8024802A` quando o serviço MU não está registrado na
  máquina; nesse caso o app usa o Windows Update padrão e registra o aviso no log.
- **Cancelamento** só acontece entre um driver e outro: as chamadas do WUAPI são síncronas e não
  podem ser abortadas no meio.
- **Versão do driver**: o WUAPI não expõe a versão como campo; ela é extraída do título do pacote.
- O app **não** instala drivers de dispositivos desconhecidos que não estejam no Windows Update.

---

## 7. Problemas comuns

| Sintoma | Causa provável | Solução |
|---|---|---|
| "Componente do Windows não encontrado" | serviço Windows Update parado | `net start wuauserv` |
| Nenhuma atualização encontrada | sistema em dia, ou driver já atualizado | normal |
| Ponto de restauração falha | Proteção do Sistema desligada / VSS parado | o app tenta habilitar; verifique `vssadmin list shadowstorage` |
| Backup exporta 0 pacotes | nenhum driver de terceiro instalado | normal em VM/instalação limpa |
| UAC não aparece | executou o `.dll` em vez do `.exe` | rode `AtualizadorDrivers.exe` |

---

## Licença

MIT.
