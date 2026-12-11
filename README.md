# RNT Studio Stream Radio (aplicativo Windows)

Aplicativo que substitui os scripts `.bat`: captura o áudio da mesa, codifica em AAC e envia ao Titan Live via SRT.

![Tela principal no ar](docs/interface/interface-onair.png)

<details><summary>Tema claro</summary>

![Tela principal no tema claro](docs/interface/interface-claro.png)

</details>

**Funções**
- Instalador único (`RntStudioStreamRadio-Setup-x.y.z.exe`) com FFmpeg embutido: não precisa baixar FFmpeg nem mexer no PATH.
- Modelos (presets) das rádios: porta e Stream ID já preenchidos. **Sem senhas e sem o endereço do servidor no repositório**: os dois são digitados no app e ficam só na configuração da máquina.
- Lista das entradas de áudio da máquina e botão **Testar entrada (sem enviar)** para conferir a modulação antes de ir ao ar.
- Medidor de modulação L/R (pico, retenção de pico, RMS), com alertas de **silêncio** e **clipping**.
- **Tema escuro ou claro** (Configurações → Aparência): muda na hora, inclusive com a rádio no ar, e fica salvo para a máquina.
- Status: PARADO / CONECTANDO / NO AR / RECONECTANDO / TESTE DE ENTRADA, tempo no ar (ou fora do ar), contagem para a próxima tentativa.
- Qualidade: bitrate real enviado e ping até o servidor (com minigráficos), quedas com faixa das últimas 24 h e tempo até reconectar, volume enviado e velocidade do encoder (deve ficar em ~1x).
- Atividade (log) na janela, com filtros Tudo / Avisos / FFmpeg, e em arquivo diário (`%ProgramData%\RNT Studio Stream Radio\logs`, 30 dias).
- **Automação** (painel de configurações):
  - **Abrir com o Windows**: inicia minimizado na bandeja ao entrar no Windows.
  - **Transmitir ao abrir**: entra no ar sozinho. Junto com a opção anterior, a rádio volta ao ar após reinício da máquina sem ninguém clicar.
  - **Reconexão automática** (ligada por padrão): após queda, tenta de novo sem limite, com espera progressiva de 1, 2, 5, 10 e 15 s. Há também um vigia de travamento: sem progresso por 15 s, o FFmpeg é reiniciado.
  - Quando ligadas, aparecem como selos ao lado do status na tela principal.
- **Atualização pelo próprio app**: consulta as Releases do GitHub ao abrir e a cada 6 h (desligável em Automação → *Verificar atualizações*). Quando há versão nova, aparece um selo verde no topo e a seção **Atualizações** nas configurações. Nada é instalado sem o operador clicar em **Atualizar agora**. Veja *Como a atualização funciona* abaixo.
- Fica na bandeja (perto do relógio). Fechar no X **não** derruba a transmissão. Para encerrar: botão direito no ícone → Sair.
- Se o app for fechado à força (Gerenciador de Tarefas, travamento), o Windows encerra o FFmpeg junto (Job Object): não fica FFmpeg "órfão" segurando o Stream ID. A desinstalação também encerra só o FFmpeg do app, sem PowerShell.
- Interface em tema escuro (WPF), com configurações em painel lateral. Mockups em `docs/interface/`.

**Onde ficam os dados**
- Configuração: `%ProgramData%\RNT Studio Stream Radio\config.json`. A passphrase SRT é gravada criptografada com DPAPI (proteção de dados do Windows, presa à máquina). Copiar o arquivo para outra máquina não leva a senha junto: lá é preciso digitá-la de novo.

**Uso na rádio**
1. Execute o instalador como administrador.
2. Abra o app. Na primeira vez o painel de configurações abre sozinho: escolha a **Rádio**, a **Entrada de áudio** e digite o **Servidor** (endereço do Titan Live) e a **Passphrase**.
3. Em **Automação**, ligue **Abrir com o Windows** e **Transmitir ao abrir** (a **Reconexão automática** já vem ligada) e clique em **Salvar**.
4. Clique em **Testar entrada** e confira a modulação. Depois clique em **Parar teste** e em **Iniciar transmissão**.
5. Remova o atalho antigo do `.bat` da pasta `shell:startup`, para não haver duas transmissões no mesmo Stream ID.

**Gerar o instalador**: GitHub Actions → workflow *Build Windows* (push na `main`, PR ou manual em "Run workflow"). O artefato é o `Setup.exe` e fica disponível por 30 dias.

**Lançar uma versão**: crie e envie uma tag `v*`. O workflow usa o número da tag como versão e publica uma **Release** com o `Setup.exe` anexado e o SHA-256 nas notas (não expira):
```bash
git tag -a v1.0.2 -m "RNT Studio Stream Radio 1.0.2" && git push origin v1.0.2
```

**Como a atualização funciona**
1. O app consulta `https://api.github.com/repos/RNT-Infraestrutura/RNT-Studio-Stream-Radio/releases/latest` (sem token, por isso o repositório precisa ser **público**) e compara a versão da tag com a instalada. Até a v1.0.9 o endereço era o da conta `infraestruturaNT`, que o GitHub redireciona para a organização; a partir da v1.0.10 o app tenta o endereço novo e, se não achar, o antigo.
2. Em **Atualizar agora**, baixa o `Setup.exe` para `%LocalAppData%\RNT Studio Stream Radio\updates` e confere o SHA-256 informado pelo GitHub. Arquivo que não confere é descartado.
3. Abre o instalador em modo silencioso. É o **próprio instalador** que pede a confirmação de administrador do Windows (UAC). Se cancelar, nada muda e a rádio continua no ar.
4. Antes de trocar os arquivos, o instalador grava o pedido `%ProgramData%\RNT Studio Stream Radio\atualizando`. O app vê o pedido, para a transmissão com calma, responde com `atualizando.ok` e fecha. A rádio fica fora do ar por cerca de 30 s. Se o app não responder, o instalador fecha o que sobrar pelo Restart Manager do Windows.
5. No fim, o instalador reabre o app como o usuário logado (nunca como administrador). Se estava no ar, volta a transmitir sozinho. Log da instalação: `%ProgramData%\RNT Studio Stream Radio\logs\atualizacao-*.log`.

O mesmo combinado vale quando alguém roda o `Setup.exe` à mão com o app aberto: o app fecha sozinho e, se estava no ar, volta a transmitir quando for reaberto (em até 30 min).

> **Antivírus:** até a v1.0.3 o app reabria a si mesmo por um script PowerShell oculto (`-EncodedCommand`), o que o Kaspersky classificou como comportamento de malware (`PDM:Trojan.Win32.Generic`). A partir da v1.0.4 não há PowerShell nem `runas` no app. Quem atualiza **a partir da v1.0.2 ou v1.0.3** ainda passa pelo método antigo: nesses PCs, instale a v1.0.4 baixando o `Setup.exe` da página de Releases. O executável ainda não tem assinatura digital, o que por si só aumenta a desconfiança de antivírus.

**Atualização automática (opcional)**: em Configurações → Atualizações, ligue **Instalar automaticamente** e informe o **horário** (24 h, ex.: `03:00`). Os dois campos são salvos na hora, mesmo com a rádio no ar.
- O instalador cria duas tarefas no Agendador de Tarefas, na pasta `RNT Studio Stream Radio`:
  - **Atualizar**: roda como SYSTEM a cada 15 min o próprio `RntStudioStreamRadio.exe --atualizacao-agendada`. Fora da janela `[horário, horário + 15 min)` ou com a opção desligada, ele sai na hora, sem acessar a rede. Dentro da janela, se houver versão nova, baixa, confere o SHA-256 e instala sem pedir confirmação. Como SYSTEM já tem permissão de administrador, não aparece o aviso do UAC.
  - **Reabrir**: sem horário; reabre o app na sessão do usuário logado (grupo Usuários, sem privilégio) depois da instalação.
- Com a rádio no ar, ela fica fora por cerca de 30 s e volta sozinha. Log: `%ProgramData%\RNT Studio Stream Radio\logs\agendada-AAAAMMDD.log` e `atualizacao-*.log`.
- Se o PC estiver desligado no horário, a atualização fica para o dia seguinte. Desinstalar remove as duas tarefas.
- A primeira versão com as tarefas (v1.0.5) precisa ser instalada uma vez pelo `Setup.exe` ou pelo botão **Atualizar agora**.

Código em `src/RntStudioStreamRadio` (.NET 8 WPF); script do instalador em `installer/RntStudioStreamRadio.iss`.

> **Latência SRT:** no FFmpeg o parâmetro `latency` da URL é em **microssegundos**. Os `.bat` usam `latency=2000`, ou seja, 2 ms e não 2 s. O app converte de ms para µs: 2000 ms vira `latency=2000000`. O SRT negocia a maior latência entre as duas pontas, então o efeito real depende também da configuração do Titan.

**Origem:** substitui os scripts `.bat` do repositório [infraestruturaNT/FFMPEG-RADIOS](https://github.com/infraestruturaNT/FFMPEG-RADIOS). Os presets em `src/RntStudioStreamRadio/Assets/presets.json` foram gerados a partir deles, sem as passphrases.
