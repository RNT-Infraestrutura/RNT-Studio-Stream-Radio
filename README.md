# RNT Studio Stream Radio (aplicativo Windows)

Aplicativo que substitui os scripts `.bat`: captura o áudio da mesa, codifica em AAC e envia ao Titan Live via SRT.

![Tela principal no ar](docs/interface/interface-onair.png)

**Funções**
- Instalador único (`RntStudioStreamRadio-Setup-x.y.z.exe`) com FFmpeg embutido: não precisa baixar FFmpeg nem mexer no PATH.
- Modelos (presets) das rádios: servidor, porta e Stream ID já preenchidos. **Sem senhas no repositório.**
- Lista das entradas de áudio da máquina e botão **Testar entrada (sem enviar)** para conferir a modulação antes de ir ao ar.
- Medidor de modulação L/R (pico, retenção de pico, RMS), com alertas de **silêncio** e **clipping**.
- Status: PARADO / CONECTANDO / NO AR / RECONECTANDO / TESTE DE ENTRADA, tempo no ar (ou fora do ar), contagem para a próxima tentativa.
- Qualidade: bitrate real enviado e ping até o servidor (com minigráficos), quedas com faixa das últimas 24 h e tempo até reconectar, volume enviado e velocidade do encoder (deve ficar em ~1x).
- Atividade (log) na janela, com filtros Tudo / Avisos / FFmpeg, e em arquivo diário (`%ProgramData%\RNT Studio Stream Radio\logs`, 30 dias).
- **Automação** (painel de configurações):
  - **Abrir com o Windows**: inicia minimizado na bandeja ao entrar no Windows.
  - **Transmitir ao abrir**: entra no ar sozinho. Junto com a opção anterior, a rádio volta ao ar após reinício da máquina sem ninguém clicar.
  - **Reconexão automática** (ligada por padrão): após queda, tenta de novo sem limite, com espera progressiva de 1, 2, 5, 10 e 15 s. Há também um vigia de travamento: sem progresso por 15 s, o FFmpeg é reiniciado.
  - Quando ligadas, aparecem como selos ao lado do status na tela principal.
- Fica na bandeja (perto do relógio). Fechar no X **não** derruba a transmissão. Para encerrar: botão direito no ícone → Sair.
- Interface em tema escuro (WPF), com configurações em painel lateral. Mockups em `docs/interface/`.

**Onde ficam os dados**
- Configuração: `%ProgramData%\RNT Studio Stream Radio\config.json`. A passphrase SRT é gravada criptografada com DPAPI (proteção de dados do Windows, presa à máquina). Copiar o arquivo para outra máquina não leva a senha junto: lá é preciso digitá-la de novo.

**Uso na rádio**
1. Execute o instalador como administrador.
2. Abra o app. Na primeira vez o painel de configurações abre sozinho: escolha a **Rádio**, a **Entrada de áudio** e digite a **Passphrase**.
3. Em **Automação**, ligue **Abrir com o Windows** e **Transmitir ao abrir** (a **Reconexão automática** já vem ligada) e clique em **Salvar**.
4. Clique em **Testar entrada** e confira a modulação. Depois clique em **Parar teste** e em **Iniciar transmissão**.
5. Remova o atalho antigo do `.bat` da pasta `shell:startup`, para não haver duas transmissões no mesmo Stream ID.

**Gerar o instalador**: GitHub Actions → workflow *Build Windows* (push na `main`, PR ou manual em "Run workflow"). O artefato é o `Setup.exe` e fica disponível por 30 dias.

**Lançar uma versão**: crie e envie uma tag `v*`. O workflow usa o número da tag como versão e publica uma **Release** com o `Setup.exe` anexado e o SHA-256 nas notas (não expira):
```bash
git tag v1.0.1 && git push origin v1.0.1
``` Código em `src/RntStudioStreamRadio` (.NET 8 WPF); script do instalador em `installer/RntStudioStreamRadio.iss`.

> **Latência SRT:** no FFmpeg o parâmetro `latency` da URL é em **microssegundos**. Os `.bat` usam `latency=2000`, ou seja, 2 ms e não 2 s. O app converte de ms para µs: 2000 ms vira `latency=2000000`. O SRT negocia a maior latência entre as duas pontas, então o efeito real depende também da configuração do Titan.

**Origem:** substitui os scripts `.bat` do repositório [infraestruturaNT/FFMPEG-RADIOS](https://github.com/infraestruturaNT/FFMPEG-RADIOS). Os presets em `src/RntStudioStreamRadio/Assets/presets.json` foram gerados a partir deles, sem as passphrases.
