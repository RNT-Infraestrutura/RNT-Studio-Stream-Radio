# RNT Studio Stream Radio (aplicativo Windows)

Aplicativo que substitui os scripts `.bat`: captura o áudio da mesa, codifica em AAC e envia ao Titan Live via SRT.

**Funções**
- Instalador único (`RntStudioStreamRadio-Setup-x.y.z.exe`) com FFmpeg embutido: não precisa baixar FFmpeg nem mexer no PATH.
- Modelos (presets) das rádios: servidor, porta e Stream ID já preenchidos. **Sem senhas no repositório.**
- Lista das entradas de áudio da máquina e botão **Testar entrada (sem enviar)** para conferir a modulação antes de ir ao ar.
- Medidor de modulação L/R (pico, retenção de pico, RMS), com alertas de **silêncio** e **clipping**.
- Status: PARADO / CONECTANDO / NO AR / RECONECTANDO, tempo no ar, número de quedas e última queda.
- Qualidade: bitrate real enviado, volume enviado, velocidade do encoder (deve ficar em ~1x) e ping até o servidor.
- Log na janela e em arquivo diário (`%ProgramData%\RNT Studio Stream Radio\logs`, 30 dias).
- Reconexão automática com espera progressiva (1, 2, 5, 10, 15 s) e vigia de travamento (sem progresso por 15 s reinicia o FFmpeg).
- Fica na bandeja (perto do relógio). Fechar no X **não** derruba a transmissão. Opções "Abrir com o Windows" e "Transmitir automaticamente ao abrir".

**Onde ficam os dados**
- Configuração: `%ProgramData%\RNT Studio Stream Radio\config.json`. A passphrase SRT é gravada criptografada com DPAPI (proteção de dados do Windows, presa à máquina). Copiar o arquivo para outra máquina não leva a senha junto: lá é preciso digitá-la de novo.

**Uso na rádio**
1. Execute o instalador como administrador.
2. Abra o app, escolha a rádio em **Rádio (modelo)**, a **Entrada de áudio** e digite a **Passphrase SRT**.
3. Clique em **Testar entrada** e confira a modulação. Depois clique em **Parar**.
4. Marque **Abrir com o Windows** e **Transmitir automaticamente ao abrir**, salve e clique em **Iniciar transmissão**.
5. Remova o atalho antigo do `.bat` da pasta `shell:startup`, para não haver duas transmissões no mesmo Stream ID.

**Gerar o instalador**: GitHub Actions → workflow *Build Windows* (push na `main`, PR, tag `v*` ou manual em "Run workflow"). O artefato é o `Setup.exe`. Código em `src/RntStudioStreamRadio` (.NET 8 WinForms); script do instalador em `installer/RntStudioStreamRadio.iss`.

> **Latência SRT:** no FFmpeg o parâmetro `latency` da URL é em **microssegundos**. Os `.bat` usam `latency=2000`, ou seja, 2 ms e não 2 s. O app converte de ms para µs: 2000 ms vira `latency=2000000`. O SRT negocia a maior latência entre as duas pontas, então o efeito real depende também da configuração do Titan.

**Origem:** substitui os scripts `.bat` do repositório [infraestruturaNT/FFMPEG-RADIOS](https://github.com/infraestruturaNT/FFMPEG-RADIOS). Os presets em `src/RntStudioStreamRadio/Assets/presets.json` foram gerados a partir deles, sem as passphrases.
