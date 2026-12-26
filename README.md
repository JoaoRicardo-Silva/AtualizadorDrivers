<p align="center">
  <img src="src/logo.png" alt="Logo do Atualizador de Drivers" width="180">
</p>

<h1 align="center">Atualizador de Drivers</h1>

<p align="center">
  <b>Windows Update &middot; NVIDIA &middot; AMD &middot; Intel &middot; Intel Wi-Fi/Bluetooth</b><br>
  <sub>WPF &middot; .NET 8 &middot; Windows 10/11 x64</sub>
</p>

<p align="center">
  <a href="README.md">Português (BR)</a> &middot; <a href="README.en.md">English</a>
</p>

---

Aplicativo desktop para Windows que descobre e instala **atualizações de drivers** a partir de
múltiplas fontes oficiais: **Windows Update / Microsoft Update** (WUAPI) e os sites de
**NVIDIA, AMD, Intel e Intel Wi-Fi/Bluetooth**. Interface no estilo do Driver Booster: lista de
drivers, status por item, barra de progresso, botão **Atualizar tudo** e checkbox para
**criar ponto de restauração** antes de instalar.

> Não usa banco de drivers próprio nem catálogo pago. Cada fonte é consultada na origem oficial:
> a API do Windows Update Agent, a API de consulta do site de drivers da NVIDIA, a página de
> downloads da Intel (gráficos) e as páginas de download de Wi-Fi e Bluetooth da Intel, além da
> página de downloads da AMD.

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
   cai automaticamente para o Windows Update padrão. Com **Incluir fabricantes** marcado,
   consulta também NVIDIA, AMD, Intel e Intel Wi-Fi/Bluetooth em paralelo.
3. Use o filtro **Fonte** para ver só uma origem. Cada linha mostra fonte, classe, fabricante,
   versão nova, versão instalada, data, tamanho e se exige reinício.
   Marque/desmarque o que quiser (tudo vem marcado).
4. Deixe marcado **Criar ponto de restauração antes de instalar** (recomendado) e
   **Backup dos drivers atuais**.
5. Clique em **Atualizar tudo** (ou **Atualizar selecionados**). O progresso aparece por item.
6. Se algum driver exigir reinício, o app pergunta se quer reiniciar agora. Com
   **Reiniciar o computador automaticamente ao concluir** marcado, ele reinicia sozinho após
   60 segundos em vez de perguntar (cancele com `shutdown /a`).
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
- **Drivers assinados**: pacotes do Windows Update já passaram pela validação da Microsoft.
  Instaladores de fabricante passam por **três travas** antes de executar: o host da URL precisa
  estar na allowlist (`download.nvidia.com`, `downloadmirror.intel.com`, `drivers.amd.com`,
  `www.amd.com`), cada redirecionamento HTTP é revalidado contra essa mesma allowlist, e a
  assinatura **Authenticode** do `.exe` precisa ser válida **e** emitida para o fabricante
  esperado (NVIDIA, Advanced Micro Devices ou Intel) conforme a fonte da atualização.
- **Integridade do download**: o instalador é gravado em um arquivo `.part` e só é movido para o
  destino quando a contagem de bytes confere com o `Content-Length`, então um download cancelado
  ou falho nunca deixa um `.exe` truncado.
- **Um driver por vez**: download e instalação são sequenciais, então uma falha não derruba o lote.
- **Reinício automático**: só acontece quando algum driver instalado informou que exige reinício e
  o checkbox está marcado. Usa `shutdown /r /t 60`, então o usuário ainda pode cancelar com
  `shutdown /a` durante a contagem.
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
  logo.ico                         ícone do .exe e da janela (gerado a partir de src/logo.png)
  App.xaml(.cs)                    inicialização e tratamento global de erros
  MainWindow.xaml(.cs)             janela: lista, progresso, log, abas
  Themes/Styles.xaml               tema escuro (cores, botões, grid, abas)
  Models/
    DriverUpdate.cs                atualização de driver + estado/progresso
    DriverSource.cs                enum de origem e tipo de pacote
    InstalledDriver.cs             driver já instalado (inventário)
  Services/
    WindowsUpdateService.cs        WUAPI: busca, download, instalação
    DriverInstallService.cs        roteia download/instalação por tipo de pacote
    VendorInstallerService.cs      baixa .exe oficial, valida assinatura, instala em silêncio
    GpuDetectionService.cs         detecta GPU e fabricante (WMI + Vendor ID PCI)
    WirelessDetectionService.cs    detecta adaptadores Intel Wi-Fi/Bluetooth (WMI + Vendor ID)
    Http.cs                        cliente HTTP (metadados 20s / download sem timeout)
    RestorePointService.cs         ponto de restauração (srclient.dll)
    DriverBackupService.cs         exportação via pnputil
    DriverInventoryService.cs      inventário via WMI
    LogService.cs                  log em memória + arquivo
    ProcessRunner.cs               execução de pnputil/powershell
    ElevationHelper.cs             checagem de admin e resumo da máquina
    Providers/
      IDriverProvider.cs           contrato de fonte de drivers
      ProviderRegistry.cs          executa provedores em paralelo e agrega
      WindowsUpdateProvider.cs     provedor WUAPI
      NvidiaProvider.cs            API oficial de drivers da NVIDIA
      AmdProvider.cs               página oficial da AMD (com fallback manual)
      IntelProvider.cs             página oficial de download da Intel (gráficos)
      IntelWirelessProvider.cs     páginas oficiais Intel de Wi-Fi e Bluetooth
  ViewModels/
    MainViewModel.cs               orquestra varredura, atualização, backup
    RelayCommand.cs                comandos sync/async
    ObservableObject.cs            INotifyPropertyChanged
  Converters/StateToBrushConverter.cs
```

---

## 6. Limites conhecidos

- **Cobertura por fabricante**: o provedor NVIDIA usa a API oficial de consulta do site de
  drivers e compara a versão instalada com a publicada. O provedor Intel lê a página oficial de
  download de gráficos (Arc / Iris Xe). O provedor **Intel Wi-Fi/Bluetooth** detecta os
  adaptadores Intel sem fio (Vendor ID `8086` em PCI e `8087` em USB) e lê as páginas oficiais
  de Wi-Fi (ID 19351) e Bluetooth (ID 18649) do Centro de Download da Intel. O provedor AMD
  depende de `amd.com`, que não publica API estável: quando a página não responde ou muda de
  formato, o app **não inventa dados** e oferece apenas o link oficial
  (`DriverPackageKind.LinkOnly`), que é aberto no navegador.
- **Versão de Wi-Fi/Bluetooth**: a versão do pacote (ex.: `24.90.0`) é comparada com os mesmos
  componentes da versão instalada (ex.: `24.90.0.3`); o quarto componente é ignorado.
- **Instaladores de fabricante** rodam em modo silencioso com os argumentos documentados
  (`-s -clean -noreboot -noeula` na NVIDIA, `-s -overwrite` nos gráficos Intel, `-s` em
  Wi-Fi/Bluetooth, `-INSTALL -SILENT` na AMD).
  Se o fabricante mudar esses argumentos, a instalação falha com o código de saída no log.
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
