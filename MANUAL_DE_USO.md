# Manual de Uso — Sistema de Votação Offline do Grêmio Estudantil (IFES)

Este guia explica, passo a passo, todo o processo de operação do sistema de votação — desde a criação da eleição até a apuração final e emissão da Ata e do Boletim de Urna.

---

## 1. Visão Geral e Papéis

O sistema funciona **100% offline** (sem internet e sem Wi-Fi) utilizando dois aparelhos ligados por **cabo USB**:

1. **Notebook (Windows):** usado pela Comissão Eleitoral e pelos Mesários para cadastrar a eleição, consultar matrículas, liberar um voto por vez e fazer a apuração final.
2. **Tablet (Android — Urna):** fica na cabine de votação para o estudante digitar o número da chapa e confirmar o voto.

### Perfis de Usuário no Notebook
- **Master (Comissão Eleitoral):** existem exatamente **dois masters**, criados na instalação. As duas senhas juntas protegem o banco de dados criptografado e a chave secreta que abre os votos. É necessário que **os dois masters** digitem suas senhas para:
  - Desbloquear o banco de dados ao abrir o programa;
  - Gerar a chave criptográfica da eleição;
  - Abrir a votação;
  - Encerrar a votação;
  - Apurar os votos.
- **Mesário:** atende a fila de alunos. Consulta a matrícula do estudante, confere o documento e clica em **Aprovar** (libera a urna para um voto) ou **Recusar**.
- **Auditor:** perfil somente-leitura para fiscais acompanharem o **Registro de Auditoria** e conferirem a integridade dos hashes.

> **Importante:** Os alunos votantes **não têm login nem senha**. Eles apenas informam sua matrícula ao mesário. O voto na urna nunca é ligado à matrícula do aluno.

---

## 1.1. Como Instalar e Abrir os Programas (PC e Tablet Android)

### A) Parte do Notebook (Windows — PC)

**Pré-requisito no Windows:** ter o **.NET 8 SDK** instalado (se ainda não tiver, abra o PowerShell ou Prompt de Comando e rode `winget install Microsoft.DotNet.SDK.8`).

1. **Para abrir o sistema normalmente (produção):**
   Abra o PowerShell na pasta `urna-gremio` e execute:
   ```powershell
   dotnet run --project src/Urna.Admin
   ```
   *(Por padrão, o banco criptografado fica guardado em `C:\ProgramData\UrnaGremio`).*

2. **Para abrir escolhendo uma pasta específica ou com o Simulador de Urna (para treinar sem o tablet):**
   ```powershell
   dotnet run --project src/Urna.Admin -- --data C:\temp\eleicao-gremio --dev
   ```
   - `--data <pasta>`: guarda o banco `eleicao.db` e o arquivo `eleicao.meta` na pasta indicada.
   - `--dev`: habilita na aba **Urna** o botão **"Conectar simulador de urna"**, permitindo testar todo o fluxo na tela do próprio PC.

3. **Como gerar um executável `.exe` independente do PC (opcional):**
   Se quiser gerar uma pasta com o `Urna.Admin.exe` pronto para clicar duas vezes e abrir:
   ```powershell
   dotnet publish src/Urna.Admin -c Release -r win-x64 --self-contained false -o .\UrnaPC
   ```
   Depois basta abrir `.\UrnaPC\Urna.Admin.exe`.

---

### B) Parte Mobile (Tablet Android — Urna)

No Android, o "executável" instalável é o arquivo **`.apk`**. Ele já está compilado e pronto na raiz do projeto com o nome **`Urna-IFES.apk`** (e também em `UIFES\app\build\outputs\apk\debug\app-debug.apk`).

**Passo 1 — Ativar a Depuração USB no Tablet (necessária para a comunicação por cabo USB):**
1. No tablet Android, abra **Configurações** → **Sobre o tablet** → **Informações do software**.
2. Toque **7 vezes seguidas** em **Número de compilação** (ou *Versão do MIUI/OS*) até aparecer a mensagem *"Você agora é um desenvolvedor"*.
3. Volte nas **Configurações** → **Sistema** → **Opções do desenvolvedor** e ative a chave **Depuração USB**.
4. Conecte o tablet ao notebook com o cabo USB. Quando aparecer um aviso na tela do tablet perguntando *"Permitir depuração USB?"*, marque **"Sempre permitir a partir deste computador"** e toque em **Permitir**.

**Passo 2 — Instalar e abrir o aplicativo da Urna (`Urna-IFES.apk`):**
Você pode instalar de qualquer uma das três formas abaixo:

- **Opção 1 (Pelo cabo USB direto do PC via ADB):**
  Com o tablet plugado no USB, rode no PowerShell na raiz do projeto:
  ```powershell
  & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r .\Urna-IFES.apk
  ```
- **Opção 2 (Copiando o arquivo `.apk` para o tablet):**
  Copie o arquivo `Urna-IFES.apk` para a pasta *Downloads* do tablet pelo cabo USB, abra o gerenciador de arquivos do tablet, toque em `Urna-IFES.apk` e confirme a instalação.
- **Opção 3 (Pelo Android Studio):**
  Abra a pasta `UIFES` no Android Studio, selecione o tablet conectado no topo e clique no botão verde **Run (▶)**.

*(Se alterar o código do Android no futuro e quiser gerar o `.apk` novamente por linha de comando, basta entrar na pasta `UIFES` e rodar `.\gradlew.bat assembleDebug`).*

Após instalar, toque no ícone **U-IFES** na tela inicial do tablet para abrir a Urna.

---

## 2. Etapa 1 — Instalação e Criação da Eleição (Preparação)

Na primeira vez que o sistema é aberto no notebook (quando ainda não existe banco de dados na pasta):

1. Aparecerá a tela de **Instalação da Eleição**.
2. Informe o **Nome da Eleição** (ex.: `Eleição Grêmio Estudantil IFES 2026`).
3. Cadastre o **Master 1** (nome, login e senha de no mínimo **10 caracteres**).
4. Cadastre o **Master 2** (nome, login e senha de no mínimo **10 caracteres**, obrigatoriamente diferente da senha do Master 1).
5. Clique em **Criar eleição**.
   - **Atenção:** Guarde muito bem as duas senhas de Master. O banco é criptografado com as duas senhas combinadas; se uma delas for perdida, os dados não podem ser recuperados.
6. Após criar, faça o **login pessoal** com um dos dois Masters para acessar o painel de preparação.

---

## 3. Etapa 2 — Cadastros (Enquanto a Eleição está "Em Preparação")

Enquanto a eleição não for aberta, os Masters devem configurar o sistema nas abas do menu lateral:

### 3.1. Configurações
- **Dígitos do número da chapa:** padrão `2` dígitos (ex.: `01` a `99`). Se quiser mudar (de 1 a 6 dígitos), faça isso **antes** de cadastrar qualquer chapa.
- **Mostrar nome e turma do aluno ao mesário:** ligado por padrão (ajuda o mesário a conferir a identidade do aluno).
- **Permitir inclusão de eleitor na hora:** ligado por padrão (permite que um Master inclua um aluno que não estava na lista durante a votação, registrando o fato na ata).
- **Voto em branco:** está **sempre permitido** por regra da Comissão Eleitoral.
- Clique em **Salvar** caso altere alguma opção.

### 3.2. Usuários (Mesários e Auditores)
1. Abra a aba **Usuários** e clique em **Novo usuário**.
2. Informe nome, login, senha (mínimo de **8 caracteres**) e escolha o perfil (**Mesário** ou **Auditor**).
3. Se um mesário esquecer a senha depois, o Master pode clicar em **Redefinir senha** nessa mesma tela.

### 3.3. Chapas
1. Abra a aba **Chapas** e clique em **Nova chapa**.
2. Preencha:
   - **Número:** exatamente a quantidade de dígitos configurada (ex.: `01`, `02`).
   - **Nome da chapa:** obrigatório.
   - **Slogan:** opcional.
   - **Mesário da chapa:** nome do fiscal/representante da chapa que assinará a Ata final (opcional).
   - **Foto:** clique em **Escolher foto…** (PNG ou JPEG). Uma janela permitirá arrastar e dar zoom para recortar a foto em formato quadrado.
   - **Integrantes:** clique em **+ Adicionar** para listar os membros e seus cargos (ex.: Presidente, Vice-Presidente) na ordem em que aparecerão na tela da urna.
3. Clique em **Ver como aparece na urna** para simular a visualização, e depois em **Salvar chapa**.

### 3.4. Eleitores (Importação de Planilha CSV ou Cadastro Manual)
1. Abra a aba **Eleitores**.
2. **Para importar uma planilha CSV:**
   - A planilha deve ter um cabeçalho com a coluna `matricula` (e opcionalmente `nome` e `turma`), separada por ponto e vírgula (`;`), vírgula (`,`) ou tabulação.
   - Clique em **Importar CSV…** e escolha o arquivo.
   - O sistema mostrará uma **Pré-visualização** sem gravar nada ainda, indicando quantas linhas são válidas, quantas já estavam cadastradas e se há linhas com erro.
   - Se houver erros, você pode clicar em **Salvar problemas em arquivo** para revisar no Excel, ou clicar em **Importar só as válidas**.
3. **Para cadastrar ou corrigir manualmente:**
   - Use o botão **Novo eleitor** para adicionar individualmente, ou os botões **Editar**, **Marcar inapto** e **Remover** na lista.

---

## 4. Etapa 3 — Chave da Eleição e Pareamento da Urna (Tablet)

Antes de abrir a votação, é preciso gerar a chave criptográfica da eleição e conectar o tablet ao notebook.

### 4.1. Gerar a Chave da Eleição no Notebook
1. No notebook (logado como Master), abra a aba **Urna**.
2. Na seção **Chave da eleição**, clique em **Gerar chave da eleição**.
3. Os **dois Masters** digitam suas senhas na caixa de confirmação.
4. O sistema exibirá a **Impressão digital** da chave (ex.: `CA5F-3015-4A8F-7C61`) e o hash do log.
   - *Como funciona:* a urna receberá apenas a **chave pública** (que só serve para trancar/selar os votos). A **chave privada** fica trancada no notebook com as senhas dos dois Masters e só será aberta na hora da apuração.

### 4.2. Parear e Conectar o Tablet Android via Cabo USB
1. No tablet Android, certifique-se de que a **Depuração USB** está ativada nas *Opções do desenvolvedor* e abra o aplicativo **U-IFES**.
2. Na aba **Urna** do notebook, veja o **Código para digitar** (14 grupos de 4 letras/números, ex.: `000G-40R4-...`).
3. No tablet Android, digite (ou cole) esse código no campo **Chave de pareamento com o notebook** e toque em **Salvar chave de pareamento**.
4. Ligue o cabo USB entre o notebook e o tablet (se o Android perguntar *"Permitir depuração USB?"*, marque *"Sempre permitir"* e confirme).
5. No notebook (aba **Urna**), clique no botão **Conectar urna (cabo USB)**.
6. O notebook fará o aperto de mão criptografado com o tablet e enviará automaticamente todas as chapas, fotos e a chave pública.
7. Confira se:
   - No notebook, a faixa ficou verde: **"Urna conectada e pronta"**.
   - No tablet, a faixa ficou verde: **"URNA PRONTA — AGUARDANDO LIBERAÇÃO DO MESÁRIO"**, exibindo a mesma **impressão digital da chave** mostrada no notebook e `Votos selados guardados nesta urna: 0`.
8. *(Opcional)* No tablet, toque em **Fixar tela (Quiosque)** para travar o aplicativo na tela antes de entregar a cabine aos eleitores.

---

## 5. Etapa 4 — Zerésima e Abertura da Votação

Com chapas, eleitores, chave gerada e urna conectada:

1. No notebook (como Master), vá para a aba **Início**.
2. Clique em **Salvar Zerésima (HTML/PDF)…** e salve o arquivo.
   - A **Zerésima** é o documento oficial que comprova que existem **0 votos** computados para todas as chapas antes da abertura da urna. Abra o arquivo salvo no navegador para imprimir ou salvar como PDF.
3. Ainda na aba **Início**, clique em **Abrir votação**.
4. Os **dois Masters** digitam suas senhas.
5. O sistema mostrará o **Hash do registro de auditoria** na abertura (clique em **Copiar** ou anote na ata física).
6. A partir deste instante:
   - A situação muda para **Votação aberta**;
   - Os cadastros de chapas, configurações e a lista de eleitores ficam **travados**;
   - O Master pode sair da sua conta clicando em **Sair** (no canto inferior esquerdo) para que o **Mesário** faça login e opere a mesa. *(Não clique em "Bloquear", pois bloquear fecha o banco de dados; use apenas "Sair")*.

---

## 6. Etapa 5 — Durante a Votação (Trabalho do Mesário e Voto na Urna)

### 6.1. Na Mesa (Notebook — Perfil Mesário ou Master)
1. O mesário entra com seu login e senha e abre a aba **Autorizar voto**.
2. Quando o estudante chega à mesa:
   - O mesário digita a **matrícula** do estudante e pressiona **Enter** (ou clica em **Consultar**).
   - Se o aluno estiver **Apto**, aparecerá o cartão com a matrícula, nome e turma.
3. O mesário confere o documento do estudante:
   - **Para liberar o voto:** clica no botão verde **Aprovar (liberar urna)**.
     - O notebook envia à urna um **bilhete anônimo de uso único**, válido por **10 minutos** (sem matrícula e sem nome).
     - Na mesma hora, a tela do tablet muda para a **Cabine de Votação**.
   - **Para recusar:** caso o aluno esteja sem documento ou com matrícula de outra pessoa, clica em **Recusar**, escolhe o motivo e confirma (o aluno continua como Apto para voltar mais tarde com o documento, mas a tentativa fica registrada no log).

### 6.2. Na Cabine (Tablet Android — Eleitor)
1. O estudante vê o visor da urna e o teclado numérico:
   - **Para votar em uma chapa:** digita os números da chapa (ex.: `01`). O visor mostra a foto, o nome da chapa, o slogan e os integrantes. Se estiver certo, aperta o botão verde **CONFIRMA**.
   - **Para corrigir:** aperta o botão laranja **CORRIGE** e digita novamente.
   - **Para votar em branco (oposição):** com o número vazio, aperta o botão branco **BRANCO** e depois o verde **CONFIRMA**.
   - **Voto nulo:** se digitar um número que não pertence a nenhuma chapa, o visor alerta em vermelho **"NÚMERO ERRADO — VOTO NULO"**. O aluno pode apertar **CORRIGE** para trocar ou **CONFIRMA** se quiser anular seu voto.
2. Ao apertar **CONFIRMA**:
   - A urna sela o voto com criptografia P-256 + AES-256-GCM, grava no banco interno do tablet com identificador aleatório (sem horário e sem ordem) e exibe a tela **FIM** com o sinal sonoro.
   - A urna avisa ao notebook apenas que o bilhete foi consumido; no notebook, o estudante passa automaticamente de **Liberado** para **Votou**, e a urna fica livre para o próximo aluno.

### 6.3. Casos Especiais Durante a Votação (Apenas Master)
- **Eleitor desistiu ou o bilhete de 10 minutos expirou:**
  - Um Master faz login, vai em **Autorizar voto**, consulta a matrícula que está como *Liberada*, preenche o motivo em **Cancelar liberação** e confirma. O bilhete é cancelado na urna e o aluno volta ao status *Apto*.
- **Aluno não está na lista de eleitores (Inclusão na hora):**
  - Um Master faz login, abre a aba **Eleitores** e clica no botão **Incluir na hora** (canto superior direito).
  - Informa a matrícula, nome, turma e a justificativa. O aluno é incluído imediatamente como *Apto* (e listado em separado na Ata final) e já pode ser aprovado na aba **Autorizar voto**.
- **Cabo USB desconectou acidentalmente:**
  - Basta reconectar o cabo e, na aba **Urna**, clicar novamente em **Conectar urna (cabo USB)**. Nenhum voto guardado na urna é perdido.

---

## 7. Etapa 6 — Encerramento, Apuração e Relatório Final

Quando todos os estudantes tiverem votado e o horário da eleição terminar:

### 7.1. Encerrar a Votação
1. Um Master faz login no notebook e abre a aba **Início**.
2. Certifique-se de que não há nenhum eleitor com votação em andamento (status *Liberado*).
3. No cartão **Encerrar a votação**, clique em **Encerrar votação**.
4. Os **dois Masters** digitam suas senhas.
5. Anote ou copie o **Hash do registro de auditoria** exibido no encerramento. A mesa não poderá mais liberar votos.

### 7.2. Coletar os Votos da Urna e Apurar
1. Verifique se a urna continua conectada pelo cabo USB (se não estiver, conecte-a na aba **Urna**).
2. Na aba **Início**, aparecerá o cartão **Apuração dos votos**.
3. Clique em **Coletar votos da urna conectada e apurar**.
4. Os **dois Masters** digitam suas senhas.
5. O notebook buscará todos os pacotes de votos selados do tablet (embaralhados), destrancará a chave privada da eleição com as duas senhas de Master e abrirá cada envelope.

### 7.3. Ver os Resultados e Regras de Apuração
Logo após a apuração, o cartão **Resultado oficial da apuração** aparece na tela **Início** com todos os dados:
- **Regras aplicadas automaticamente (Comissão Eleitoral):**
  - **Votos válidos** = soma dos votos em chapas + votos em branco.
  - **Votos nulos** são cancelados e ficam fora dos votos válidos (aparecendo à parte para conferência do total).
  - **Regra de oposição (Votos em Branco):** se os votos em branco ultrapassarem **estritamente 50% dos votos válidos** (mais da metade), a eleição é declarada **ELEIÇÃO ANULADA** com a respectiva justificativa. Caso contrário, a chapa com mais votos é declarada **CHAPA ELEITA** (ou **EMPATE** se houver empate no primeiro lugar).
- **Conferência de Auditoria:** o painel mostra lado a lado o total de **Votos na urna** e o total de **Eleitores que votaram** na mesa, além dos votos e percentuais de cada chapa, brancos e nulos.

### 7.4. Emitir a Ata e Boletim de Urna (PDF / Impressão)
1. Abaixo do resultado na tela **Início**, revise o **Texto legal da ata** (ele já vem preenchido com o texto padrão baseado na Lei do Grêmio Livre nº 7.398/1985 e na LGPD, mas pode ser editado pela Comissão se necessário).
2. Clique em **Salvar Ata e Boletim de Urna (HTML/PDF)…** e escolha onde salvar o arquivo.
3. Abra o arquivo `.html` salvo em qualquer navegador (Edge, Chrome, Firefox) e pressione **Ctrl + P**:
   - Escolha **Salvar como PDF** ou envie diretamente para uma impressora.
   - O documento gerado já inclui:
     - Quadro completo de votos e percentuais por chapa, brancos e nulos;
     - Conferência entre caderno de votação e votos na urna;
     - Impressão digital da chave da eleição e hash final da cadeia do log de auditoria;
     - Lista nominal de todos os eleitores incluídos na hora e suas justificativas;
     - Declaração legal;
     - Linhas de assinatura prontas para os **dois Masters da Comissão Eleitoral** e para o **Mesário de cada chapa**.

---

## 8. Etapa 7 — Consulta e Exportação do Registro de Auditoria (Log)

A qualquer momento (inclusive após a apuração), Masters e Auditores podem abrir a aba **Registro**:

1. Clique em **Verificar agora** na faixa do topo para o sistema recalcular toda a cadeia criptográfica de hashes (SHA-256) desde a instalação até o último evento, confirmando que **nenhum registro foi adulterado ou apagado**.
2. Use a barra de busca ou os filtros (*Acesso*, *Usuários*, *Chapas*, *Eleitores*, *Configurações*, *Votação*, *Sistema*) para inspecionar qualquer evento com data e hora.
3. Clique em **Salvar registro em CSV** para exportar toda a trilha de auditoria (com os hashes de cada linha) e anexar aos arquivos oficiais da Comissão Eleitoral.
