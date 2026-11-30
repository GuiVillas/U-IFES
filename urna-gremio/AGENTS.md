# AGENTS.md — Sistema de Votação Offline para Grêmio Estudantil

Este arquivo reúne **todo o contexto necessário** para qualquer pessoa ou agente de IA continuar o projeto.
O andamento (o que está feito, o que falta) fica em `PROJECT_STATUS.md`. **Leia os dois antes de mexer em qualquer coisa
e atualize o `PROJECT_STATUS.md` ao final de cada etapa.**

---

## 1. Objetivo

Sistema para ajudar a eleição de grêmio estudantil (contexto: IFES Campus Serra), funcionando **sem internet** e
resistente a violação. Um único local de votação, uma única urna.

Dois aparelhos:

| Aparelho | Função | Quem usa |
|---|---|---|
| **Notebook (Windows)** | Administração: cadastros, lista de eleitores, liberação do voto por matrícula, abertura/encerramento, apuração | Comissão Eleitoral (masters) e mesários |
| **Tablet (Android)** | **Urna**: o eleitor digita o número da chapa e confirma | Eleitor |

Os alunos votantes **não têm usuário**: o mesário digita a matrícula no notebook e libera o voto.

## 2. Decisões já tomadas (não reabrir sem motivo)

- **Criptografia do protocolo (decisão 2026-11-20): primitivos nativos das plataformas** (ECDH P-256, HKDF-SHA256, HMAC-SHA256, AES-256-GCM) em vez de libsodium; sem bibliotecas nativas extras.
- **Comunicação entre aparelhos: cabo USB ou Bluetooth.** Nunca Wi-Fi/rede local, nunca servidor com porta aberta.
  Começar por Bluetooth (mais simples de testar) e depois USB. Protocolo próprio, autenticado e criptografado,
  independente do transporte. Pareamento na preparação por QR lido pela câmera do tablet (chave nunca trafega pelo ar).
  Contingência extra: modo sem rádio (QR de autorização mostrado no notebook e lido pelo tablet).
- **Regras da comissão (ver 3.1):** nulo cancela, branco = oposição (>50% dos válidos anula), mesário aprova cada aluno, comissão abre/encerra, relatório com assinaturas.
- **Sigilo do voto:** nada pode ligar matrícula a voto, nem por horário preciso nem por ordem de gravação.
- **Dois masters (Comissão Eleitoral):** o banco do notebook só abre com **as duas senhas juntas**. Abrir/encerrar
  votação e apurar exigem os dois. Inclusão de eleitor "na hora" exige **apenas um** master.
- **Stack:** tablet em **Android nativo (Kotlin + Jetpack Compose)**; notebook em **C# / .NET 8 (WPF)**.
  CodeIgniter4/PHP foi descartado aqui (exigiria servidor/porta aberta e deixaria o banco em pasta acessível).
- **Banco:** SQLite criptografado com **SQLCipher**. Senhas de usuários com **Argon2id**.
  Criptografia geral com bibliotecas consolidadas (libsodium no protocolo), nunca algoritmo próprio.
- **Matrícula:** texto livre (mistura de letras e números). Único campo obrigatório do eleitor; nome, turma e
  "extras" são opcionais. Mostrar os dados na aprovação do mesário é uma opção, **ligada por padrão** (decisão de 2026-11-18).
- **Número da chapa:** texto (preserva zero à esquerda), 2 dígitos (01 a 99) por padrão, mas o tamanho é configurável.
- **Sem impressora:** zerésima, ata e boletim de urna (BU) saem como PDF com QR e hash.
- **Regras eleitorais:** seguir o que é mais comum (voto em branco, nulo, turno único). O edital/regimento do
  grêmio ainda não foi obtido; quando chegar, ajustar.
- **Listas de eleitores:** importação por CSV, cadastro manual e inclusão na hora (último recurso, marcada no log e na ata).

## 3. Perfis de acesso

| Ação | Master | Auditor | Mesário |
|---|:-:|:-:|:-:|
| Cadastrar usuários, chapas, eleitores | ✔ | | |
| Ver log e relatórios | ✔ | ✔ | |
| Liberar votação por matrícula | ✔ | | ✔ |
| Abrir/encerrar votação e apurar | ✔ (os dois) | | |
| Incluir eleitor na hora | ✔ (um basta) | | |

Cadastros de chapas e eleitores **travam** quando a eleição é aberta (exceto a inclusão na hora).

### Regras de usuários (Etapa 1.2, implementadas)

- Só existem **dois masters** (os da instalação): não se cria outro e não se desativa nenhum. A senha de master
  **não é trocada pelo sistema** por enquanto (é parte da chave do banco; re-chaveamento fica para a Fase 7).
- Mesário/auditor: senha mínima de **8** caracteres (masters: 10), máximo 128. Master cadastra, redefine a senha e
  desativa; o próprio usuário pode trocar a sua. Usuários **nunca são apagados**, só desativados.
- Login: 3 a 32 caracteres (letras sem acento, números, ponto, hífen, sublinhado), sem diferenciar maiúsculas.
- **5 erros seguidos bloqueiam o login por 5 minutos** (troca de senha com a senha atual errada também conta).
  Mensagem de erro igual para "login inexistente" e "senha errada". O texto digitado em login inexistente **não** vai
  para o log (pode ser uma senha digitada no campo errado).
- Depois de desbloquear o banco com as duas senhas, cada master também faz **login pessoal** (para o log saber quem
  fez o quê).
- Todo serviço novo deve chamar `UserService.Authorize(session, permissão)` antes de agir (confere no banco se o
  usuário continua ativo e com o mesmo perfil) e gravar a alteração e o log **na mesma transação**.

### Regras de chapas e configurações (Etapa 1.3, implementadas)

- Chapa: **número** (texto, só 0-9, exatamente `digitos_chapa` dígitos, zero à esquerda preservado, nunca só zeros),
  **nome** (obrigatório, até 100), **slogan** (opcional, até 200), **foto** (opcional, PNG ou JPEG conferido pelo
  conteúdo, até **5 MB** guardada) e **integrantes** (até 30; nome obrigatório, cargo opcional) e **mesário da chapa** (opcional, até 100; assina o relatório final). Número único.
- Só **master** gerencia chapas (`ManageSlates`) e configurações (`ConfigureElection`); só com a eleição em
  **PREPARAÇÃO** (`ElectionLockedException` depois). Leitura continua permitida depois.
- Configurações (`ElectionSettingsService`): **voto em branco** (sempre ligado, não configurável), dados do aluno ao
  mesário na aprovação (ligado), inclusão na hora (ligada), **dígitos da chapa** (padrão 2; aceita 1 a 6; só muda sem chapas).
- Voto em branco = botão próprio na urna (não é chapa nem número); **nulo = número que não existe**.
- Todo acesso à conexão do banco passa pelo `vault.SyncRoot` (uma conexão, uma transação por vez).

### Regras de eleitores (Etapa 1.4, implementadas)

- **Matrícula:** 3 a 30 caracteres entre letras sem acento, números e `- . _ /` (exemplo real: `12341QWWER1234`).
  Guardada em **MAIÚSCULAS**; única sem diferenciar maiúsculas. Nome (≤100), turma (≤30) e "extras" são opcionais.
- **Situações:** `APTO`, `LIBERADO`, `VOTOU`, `INAPTO`. Inapto nunca pode ser liberado; só se alterna apto/inapto
  enquanto o eleitor não foi liberado nem votou, e só em PREPARAÇÃO.
- **Importação em duas etapas (só CSV):** `PreviewImport` lê e **não grava nada**; `CommitImport` grava as linhas
  válidas da pré-visualização de uma vez (tudo ou nada) e confere tudo de novo. A **interface deve perguntar** ao
  master: "importar só as válidas" ou "corrigir a planilha e reimportar".
- CSV: `;`, `,` ou tabulação; UTF-8 (com/sem BOM), UTF-16 com BOM ou Latin-1; cabeçalho obrigatório com a coluna
  `matricula` (aceita acento/maiúsculas, `mat`, `registro`); `nome`/`aluno` e `turma` opcionais; **outras colunas
  viram "extras"**. Limites: 5 MB, 20.000 linhas, 20 colunas extras. Matrículas já cadastradas são **ignoradas**
  (não é erro, não sobrescreve); repetidas no arquivo são erro na linha seguinte.
- **Inclusão na hora:** só com a eleição **ABERTA**, opção ligada e **um master**; justificativa **opcional**; origem
  `NA_HORA`; vai para o log (com matrícula e justificativa) e para a ata (Fase 6).
- Log de importação guarda só contagens (nunca a lista de matrículas); operações individuais guardam a matrícula.
- Em PREPARAÇÃO o master cadastra, edita (nome/turma), marca inapto e remove; depois que abre, só lê e inclui na hora.

### Regras da mesa (Fase 2, implementadas)

- **Só com a votação ABERTA** (`ElectionLifecycleService.Open/Close(session, senhaA, senhaB)`): **exige as senhas dos DOIS masters** (só as senhas, em qualquer ordem, sem login; `UserService.VerifyMasterPair`). Erro soma no bloqueio de 5 tentativas/5 min do master não reconhecido (ação `CONFIRMACAO_FALHA`) e nunca diz qual senha falhou. O log `ELEICAO_ABERTA/ENCERRADA` grava os dois logins e o hash do log antes da ação; a tela mostra o hash final para anotar na ata. Um master só continua bastando para: cancelar liberação, incluir eleitor na hora, regerar chave de pareamento. A apuração (Fase 6) também exigirá os dois.
  Abrir exige ao menos 1 chapa e 1 eleitor apto; encerrar é bloqueado enquanto houver eleitor LIBERADO sem ter votado.
- `VotingDeskService.Lookup` (só lê): resultados Ready, InvalidFormat, NotFound, Ineligible, AlreadyReleased, AlreadyVoted, ElectionNotOpen.
  Se "mostrar dados do aluno" estiver desligado, o **Core** remove nome, turma e extras (só a matrícula sai).
- **Aprovar:** APTO → LIBERADO (log `VOTO_APROVADO`, só matrícula). **Recusar:** eleitor continua APTO; motivo (lista: sem documento, matrícula de outro aluno,
  outro motivo) + observação (obrigatória em "outro", até 200) no log `VOTO_RECUSADO`. **Cancelar liberação:** só master (`ManageVoters`), motivo obrigatório,
  LIBERADO → APTO (log `LIBERACAO_CANCELADA`). O log registra o usuário logado (não o mesário da chapa).
- Mesário e master aprovam/recusam; auditor não usa a mesa. **Inclusão na hora** fica para a Fase 6. A passagem LIBERADO → VOTOU vem com a urna (Fases 3-4).

### Regras do protocolo e da liberação (Fase 3, implementadas; ver PROTOCOL.md)

- **Aprovar só com a urna conectada e pronta** (`UrnaLink.State == Ready`). Aprovar cria um **bilhete** aleatório de 16 bytes, de uso único, válido por **10 minutos**
  (`VotingDeskService.TicketValidity`), sem qualquer dado do eleitor; vai para a urna por `Authorize`. Se a urna não aceitar/responder, `AbortRelease` desfaz (eleitor volta a APTO, log `LIBERACAO_FALHOU`).
- Tabela `liberacao` (eleitor, bilhete, prazo, situação ATIVA/CONCLUIDA/CANCELADA) só existe no notebook. Urna avisa `VoteDone(bilhete)` → `CompleteVote` marca VOTOU e grava `VOTO_CONCLUIDO`
  (bilhete inativo/desconhecido vira `VOTO_CONCLUIDO_CONFLITO`). `CancelRelease` (master) cancela também o bilhete na urna.
- Chave de pareamento: 32 bytes no banco (`urna_pareamento`), mostrada em QR + código na tela **Urna** (só master); refeita só em PREPARAÇÃO; nunca vai para o log.
- **Chave da eleição (Fase 4a):** `ElectionKeyService.Generate(session, senhaA, senhaB)` (dois masters, só em PREPARAÇÃO) cria o par P-256; a pública vai para a urna, a privada (32 bytes) fica em `chave_eleicao`
  cifrada pelas duas senhas (`KeyDerivation.DeriveElectionKeyWrap`); `UnlockPrivateKey` (dois masters, loga `CHAVE_ELEICAO_ABERTA`) será usada na apuração. **Abrir a votação exige a chave gerada.** Logs: `CHAVE_ELEICAO_GERADA/REFEITA` (com impressão digital, sem segredo).
- **Configuração da urna:** `ElectionConfigService.Build` monta `ElectionConfig` (chapas, fotos, dígitos, chave pública); `UrnaLink.SendConfigAsync` envia em pedaços (PROTOCOL.md §7); a urna só fica pronta depois de aceitar. Enviada ao conectar, ao abrir a votação e pelo botão da tela Urna.
- **Voto selado:** `SealedVote.Seal/Open` (PROTOCOL.md §8), 125 bytes fixos. O voto **fica na urna**; `VoteDone` vai com envelope vazio. O simulador (`requireConfig: true` no app) sela e guarda votos para teste.
- Simulador de urna: só com `--dev` (janela própria); em memória, mesmo protocolo. Bluetooth e USB entram na Fase 5 implementando `IFrameTransport`.

## 3.1 Regras da Comissão Eleitoral (recebidas em 2026-11-18)

Estas regras vêm da comissão e **têm prioridade** sobre o que foi assumido antes.

1. **Nulo cancela o voto:** voto nulo (número inexistente) não entra na apuração; o eleitor consta como "votou" no comparecimento e os nulos
   aparecem à parte no relatório.
2. **Branco é oposição:** conta como voto contra todas as chapas. **Se os brancos passarem de 50% dos votos válidos
   (votos em chapas + brancos, sem os nulos), a eleição é ANULADA.** "Passar de 50%" = estritamente maior (50% exato não anula).
   O sistema só **registra** "eleição anulada" (com a justificativa no relatório); nova eleição é decisão da comissão, fora do sistema.
3. **O mesário aprova cada aluno antes de ele votar.** A tela de aprovação mostra os dados do aluno (matrícula, nome, turma, se cadastrados;
   sem dados, só a matrícula) com dois botões, **Aprovar** e **Recusar** (motivo da recusa gravado no log). Mostrar os dados é uma opção
   **ligada por padrão** e desativável em Configurações. Eleitor incluído na hora também precisa ser aprovado pelo mesário.
4. **A Comissão inicia e encerra a eleição** (os dois masters, como já planejado).
5. **Relatório final (PDF, impresso fora do sistema)** para transparência: resultado (por chapa, brancos, nulos, comparecimento, situação válida/anulada),
   dados de auditoria (horários, incluídos na hora com justificativa, hash do log, conferência votos × votaram), **texto legal** e **assinaturas**:
   uma linha para o mesário de **cada chapa** (nome vindo do campo "Mesário da chapa" do cadastro, opcional) e **uma linha para cada
   master** (membros da Comissão). O texto legal é um **texto-padrão editável** deduzido (base: Lei 7.398/1985, regimento/edital do grêmio,
   LGPD) e deve ser revisado pela comissão antes do uso real.

**Decisões do dono (2026-11-18):** o **voto em branco é sempre ligado** (sem opção de desativar; o banco impõe `permitir_voto_branco = 1`). Os **masters
continuam com permissão de autorizar votos** ("controle total"); o mesário só autoriza.

## 4. Fluxo da votação

1. Mesário digita a matrícula → notebook valida (existe, apta, ainda não votou).
2. Notebook libera **uma** votação na urna (autorização de uso único).
3. Eleitor digita o número da chapa → tela de confirmação (chapa, branco ou nulo) → confirma.
4. A urna grava o voto **selado** e avisa "concluído"; o notebook marca a matrícula como `VOTOU`.

Dois registros que **nunca se cruzam**: lista de comparecimento (notebook) e votos (urna).

## 5. Segurança — princípios inegociáveis

1. **Sem rede.** Nenhum código que abra socket de rede/porta, nenhuma telemetria, nenhuma chamada HTTP.
2. **Falhar fechado.** Se SQLCipher não estiver disponível, o sistema **aborta** em vez de criar banco sem criptografia.
3. **Segredos nunca em disco** (senhas, chaves). Só salts e parâmetros do KDF ficam em `eleicao.meta`.
4. **Nada de senha/chave/matrícula+voto em log.** O log registra ações, não segredos.
5. **Voto selado (planejado):** o tablet recebe só a chave pública da eleição e **só consegue gravar**, nunca ler.
   A chave privada é dividida entre os dois masters e só existe na apuração. Votos são guardados **sem ordem de
   inserção** e sem horário preciso (evita cruzar com a ordem das liberações no notebook).
6. **Log de auditoria encadeado por hash** (cada registro inclui o hash do anterior) + gatilhos que bloqueiam
   UPDATE/DELETE. O **hash da cabeça** do log deve ir para a ata na abertura e no fechamento, pois apagar só o
   último registro não quebra a cadeia.
7. **Urna em modo quiosque** (Android Lock Task Mode com Device Owner): sem barra de status, sem home, sem
   configurações. Pré-requisito: tablet recém-resetado, sem conta Google.
8. **Procedimento importa tanto quanto código:** lacre físico, fiscais, ata, zerésima assinada, conferência
   "votos na urna = matrículas marcadas como votou". O objetivo é tornar a fraude **difícil e detectável**.
9. **LGPD:** matrícula é dado pessoal (muitos alunos são menores). Definir retenção e apagamento ao final.

## 6. Arquitetura do repositório

```
urna-gremio/
├─ AGENTS.md              (este arquivo)
├─ PROJECT_STATUS.md      (andamento)
├─ src/
│  └─ Urna.Core/          biblioteca SEM interface: criptografia, banco, regras, log
│     ├─ Security/        KdfParams, PasswordHasher (Argon2id), KeyDerivation (2 senhas → chave do banco),
│     │                   Role, Permissions (matriz), Session, LoginRules
│     ├─ Storage/         ElectionVault (cria/abre banco), Schema, VaultMeta, SqliteBootstrap
│     ├─ Protocol/        IFrameTransport (+ memória), PairingKey (QR/código), ProtocolCodec (mensagens), SecureChannel (ECDH P-256 + HKDF + AES-GCM),
│     │                   UrnaLink (lado do notebook), SimulatedUrna (urna de mentira). Spec e vetores: PROTOCOL.md
│     ├─ Voting/          SealedVote (voto selado ECDH+HKDF+AES-GCM), VoteChoice/VoteKind
│     ├─ Pairing/         PairingService (chave de pareamento guardada no banco; só master)
│     ├─ Audit/           AuditLog (log encadeado por hash; Append pode participar de uma transação do chamador),
│     │                   AuditService (leitura e verificação com permissão ViewLog; a verificação grava LOG_VERIFICADO)
│     ├─ Users/           UserService (login, cadastro, ativar/desativar, senhas, Authorize), exceções
│     ├─ Elections/       ElectionState, ElectionSettingsService (voto em branco, dígitos da chapa, flags)
│     ├─ Slates/          SlateService (CRUD de chapas), SlateRules (validações), SlateInfo/SlateMember
│     ├─ Voters/          VotingDeskService (mesa do mesário: consulta/aprova/recusa/cancela liberação), VoterService (cadastro, importação, inclusão na hora, busca), VoterRules,
│                         CsvParser, VoterImporter (pré-visualização do CSV), VoterModels
│  └─ Urna.Admin/         app WPF do notebook (MVVM simples, sem bibliotecas extras)
│     ├─ Theme/           Theme.xaml (visual flat: cores, botões, campos, cartões, menu)
│     ├─ Infrastructure/  ToastService (toasts), ResponsiveGrid (painel responsivo), ImageHelper, ObservableObject, RelayCommand, AppState (cofre + serviços + sessão),
│     │                   StartupOptions (--data, --idle-seconds), DataLocation (pasta + ACL), IdleMonitor
│     ├─ ViewModels/      Shell (troca de telas), Setup, Unlock, Login, Main (menu por permissão), Home, Users, Slates, Voters, Settings,
│     │                   ChangePassword, Placeholder, Error (`Friendly(ex)` traduz erros esperados dos serviços)
│     └─ Views/           uma View por ViewModel (DataTemplates implícitos em App.xaml)
├─ tests/
│  └─ Urna.Core.Tests/    xUnit
└─ (futuro) protocolo compartilhado, app Android da urna

### Decisões da Etapa 1.6 (telas WPF)
- Desbloqueio: os dois masters digitam as senhas em qualquer ordem (`ElectionVault.OpenAnyOrder`; continua exigindo as DUAS).
- Pasta de dados padrão: `%ProgramData%\UrnaGremio`, com restrição de acesso (SYSTEM, Administradores, usuário atual) em melhor esforço;
  backup em pen drive na Fase 7. Qualquer pasta pode ser usada com `--data <pasta>` (testes).
- Visual flat profissional: **verde IFES** (`AccentBrush` #2B8A3E) como cor principal, **cantos retos** (CornerRadius 0), sem brilho nem sombras.
- Logout automático por inatividade (padrão 10 min) para master e auditor, não para mesário; `--idle-seconds N` para testar.
- Fluxo: sem banco → Instalação; com banco → Desbloqueio (2 senhas) → Login pessoal → painel com menu por permissão.
  "Sair" volta ao login (banco aberto); "Bloquear" (só master) fecha o banco e volta ao desbloqueio.
- Projeto WPF precisa de `<Using Include="System.IO" />` no csproj. Erros inesperados nas telas mostram `Describe(ex)` (mensagem, tipo e início da pilha).
- Usuários: criar/redefinir/ativar (desativar pede confirmação). Configurações: alterações só valem ao clicar em Salvar.
  Master não troca senha pela tela (é parte da chave do banco): "Trocar minha senha" só para mesário/auditor.
- Chapas (tela): cartões com foto; formulário com integrantes na ordem digitada (setas para reordenar); remover exige digitar o
  número da chapa (`TypeToConfirmDialog`); "Ver como aparece na urna" é só uma simulação (a urna real é a Fase 4).
- Responsividade: janela mínima 640×520; usar `infra:ResponsiveGrid` (colunas conforme a largura) em vez de Grids de colunas fixas,
  `MaxWidth` em vez de `Width` em cartões, e ajustar menu/margens em janela estreita (ver `MainView`).
- Foto da chapa: arquivo de origem até 20 MB (só na tela); a janela `PhotoCropDialog` recorta em **quadrado** (JPEG até 800×800,
  fundo branco, orientação EXIF respeitada) e só então vai ao Core. Cartões e urna exibem sempre foto quadrada.
- Eleitores (tela): resumo, busca (matrícula ou nome, 100 por vez + "Mostrar mais"), cadastro manual, editar, inapto/apto, remover (confirmação simples).
  Importação CSV: botão "Importar CSV…" → pré-visualização sem gravar → "Importar só as válidas" ou "Cancelar e corrigir a planilha"; os problemas podem ser
  salvos em CSV (células protegidas contra fórmulas do Excel).
- Diálogos: nunca `MessageBox`; usar `ConfirmDialog.Ask(...)` ou janelas que herdam `DialogWindow`. Buscas: controle `SearchBox` + `TextMatch.Contains` (ignora acento/maiúscula).
- Autorizar voto (tela): campo de matrícula (Enter consulta), card com os dados, Aprovar/Recusar (chips de motivo + observação), contagens e atendimentos recentes.
  Início (master): cards "Abrir votação" / "Encerrar votação" (diálogo `MastersConfirmDialog` com as duas senhas; depois mostra o hash do log com botão Copiar).
- Registro (tela): do mais recente ao mais antigo, rótulos em português (`LogLabels`; código técnico em letra pequena), busca, chips por tipo,
  100 por vez, faixa de integridade com o hash da cabeça (para a ata) e "Verificar agora". Só a verificação grava no log (abrir a tela não grava).
  Cadeia quebrada: aviso vermelho e linha destacada, **sem bloquear** o sistema (decisão fica com a Comissão). "Salvar registro em CSV" exporta tudo, com o hash.
- Mensagens ao usuário: **toasts** (canto superior direito, flat, barra colorida por tipo, somem sozinhos e têm ✕). Nos ViewModels usar
  `Warn` (dado faltando/inválido), `Fail` (erro), `Succeed` (concluído) e `Notice` (informação). Não criar banners inline novos
  (só avisos permanentes, como "configurações travadas").
- Telas só chamam serviços do Core; Argon2 sempre em `Task.Run` para não travar a janela.
```

Derivação da chave do banco: `Argon2id(senha1, salt1)` e `Argon2id(senha2, salt2)` → concatenados → `HKDF-SHA256`
(com `dbSalt`) → chave de 256 bits passada ao SQLCipher como chave bruta. Salts e parâmetros ficam em
`eleicao.meta` (não secretos). **Perder o `eleicao.meta` ou as duas senhas = perder os dados.** Fazer backup do
`.meta` junto com o banco.

## 7. Convenções

- Identificadores C# em **inglês**; nomes de tabelas/colunas do banco em **português** (termos do domínio:
  `eleitor`, `chapa`, `usuario`); textos de interface, mensagens de erro e comentários em **português**.
- .NET 8, `Nullable` habilitado. Testes com xUnit. Nada de lógica de negócio dentro de telas WPF: telas só chamam o Core.
- Senhas de master: mínimo de 10 caracteres, e as duas precisam ser diferentes. Logins de master também são
  normalizados (minúsculas) na instalação.

## 8. Como rodar

Requisitos no Windows: **.NET 8 SDK** (`winget install Microsoft.DotNet.SDK.8`) e VS Code com a extensão C# Dev Kit
(não precisa do Visual Studio).

```
dotnet test tests/Urna.Core.Tests
dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste
dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste --idle-seconds 15
```

Na primeira execução o `dotnet` baixa pacotes do NuGet (precisa de internet só no computador de desenvolvimento).

## 9. Protocolo de trabalho (preferência do dono do projeto)

Aprendizado passo a passo, em cada etapa: **1) explicar → 2) confirmação explícita → 3) implementar → 4) testar
→ só então avançar.** Não implementar a etapa seguinte sem confirmação.

**Limitação do ambiente de IA usado até aqui:** o ambiente da IA não consegue baixar o .NET nem pacotes NuGet, então
**o código é escrito sem ser compilado por ela**. Nada é "testado" até o dono rodar `dotnet test` e confirmar. Se
falhar, colar o erro e corrigir antes de avançar. Marcar em `PROJECT_STATUS.md` o que foi realmente testado.

## 10. Roteiro de fases

1. **Núcleo do notebook** (Core): banco criptografado, dois masters, usuários/perfis, chapas, eleitores
   (CSV, manual, na hora), log encadeado. Depois, telas WPF.
2. Fluxo do mesário e lista de comparecimento.
3. Protocolo seguro entre os aparelhos (primeiro com simulador).
4. App da urna (tela de voto, confirmação, branco/nulo, voto selado).
5. Modo quiosque e conexão real (Bluetooth, depois USB).
6. Cerimônia completa: zerésima, abertura/fechamento com dois masters, apuração, ata e BU em PDF com QR e hash.
7. Contingências, backup, teste público com dados fictícios, endurecimento.

## 11. Referências da pesquisa

- Lei 7.398/1985 (Lei do Grêmio Livre): escolha por voto direto e secreto, observando a legislação eleitoral no que couber.
- Editais de grêmio (ex.: Ifes Campus Alegre): comissão eleitoral, inscrição de chapas, fiscais, apuração, ata, impugnação.
- Urna eletrônica do TSE: assinatura digital e lacração, zerésima, boletim de urna, RDV (voto sem ligação com o eleitor), log.
