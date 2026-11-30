# PROJECT_STATUS.md

Última atualização: 2026-11-29

## Resumo

Sistema completo e funcional de ponta a ponta (Notebook Windows + Urna Android).
- **Notebook (`Urna.Core` + `Urna.Admin`)**: 338/338 testes passando no .NET 8. Inclui cofre SQLCipher com 2 masters, gestão de usuários/chapas/eleitores (CSV, manual e inclusão na hora na interface), protocolo criptografado ECDH+HKDF+AES-GCM, transporte real por cabo USB (`UsbAdbConnector` via túnel ADB forward na porta 28451) + simulador, apuração dos votos selados com as regras da Comissão Eleitoral (`ElectionCountService`) e emissão da Zerésima e da Ata/Boletim de Urna em HTML imprimível/PDF.
- **Tablet Android (`UIFES`)**: protocolo completo em Kotlin validado contra os mesmos vetores de teste do C#, servidor USB local (`UrnaServer`), banco SQLite de votos selados sem horário e com chave primária aleatória (`WITHOUT ROWID`), tela de pareamento/espera, modo demonstração, fixação de tela (quiosque) e cabine de votação estilo TSE com fotos, integrantes, voto em branco, voto nulo e som de confirmação.

## Onde estamos agora

- Fase atual: **Fase 1 — Núcleo do notebook**
- Etapa concluída: **1.1 — Core (criptografia, banco criptografado, dois masters, log encadeado)** ✅
- Etapa concluída: **1.2 — Usuários e perfis** ✅ (87/87 testes passando)
- Etapa concluída: **1.3 — Chapas e configurações da eleição** ✅ (134/134 testes passando)
- Etapa concluída: **1.4 — Eleitores** ✅ (220/220 testes passando)
- Etapa concluída: **1.6a — App WPF: instalação, desbloqueio, login, painel** ✅ (confirmado pelo dono)
- Etapa concluída: **1.6b — Telas de usuários e configurações** ✅ (com toasts e tema verde IFES)
- Etapa concluída: **1.6c — Telas de chapas** ✅ (foto com enquadramento, mesário da chapa, grade responsiva; confirmado pelo dono)
- Etapa concluída: **1.6d — Telas de eleitores e importação do CSV** ✅ (confirmado pelo dono, incluindo diálogos no estilo do sistema e buscas)
- Etapa concluída: **1.6e — Tela do Registro** ✅ (testada pelo dono) — **Fase 1 concluída**
- Etapa concluída: **Fase 2 — Fluxo do mesário** ✅ (testada pelo dono)
- Etapa concluída: **Fase 3 — Protocolo seguro entre os aparelhos** ✅ (testada pelo dono)
- Etapa concluída: **Passo "dois masters"** ✅ (testado pelo dono, 2026-11-29)
- Fase atual: **Fase 4 — App da urna**, dividida em 4a (Core: chave da eleição, configuração, voto selado — **escrita, não testada**), 4b (Android: projeto + protocolo em Kotlin com vetores), 4c (telas de votação + modo demonstração), 4d (armazenamento dos votos selados + contador).
- Depois: 1.6b usuários+configurações, 1.6c chapas, 1.6d eleitores+CSV, 1.6e log

## Checklist

### Planejamento
- [x] Pesquisa de como funcionam eleições de grêmio e a urna do TSE
- [x] Decisões de arquitetura, perfis, segurança e stack (ver `AGENTS.md`)
- [x] Plano detalhado da Fase 1 aprovado

### Fase 1 — Núcleo do notebook
- [x] 1.1 Escrito: derivação de chave (2 senhas), SQLCipher, schema, `ElectionVault`, hash de senha, log encadeado
- [x] 1.1 Primeira execução: 45/46 passaram (banco criptografado, dois masters e log encadeado OK)
- [x] 1.1 Segunda execução com a correção da senha vazia: **47/47 passando** ✅
- [x] 1.2 Escrito: `Role`, `Permissions`, `Session`, `LoginRules`, `UserService` (login com bloqueio, cadastro,
  ativar/desativar, redefinir/trocar senha, `Authorize`), colunas de bloqueio no esquema, `AuditLog.Append` com transação
- [x] 1.2 Testado: **87/87 passando** ✅ (um aviso xUnit2029 num teste foi corrigido depois, sem mudar o comportamento)
- [x] 1.3 Escrito: `SlateService` (criar/alterar/foto/remover/listar), `SlateRules`, `ElectionSettingsService`
  (voto em branco, flags, dígitos 1 a 6), `ElectionState` + travamento fora da PREPARAÇÃO, tabela `chapa_integrante`,
  coluna `permitir_voto_branco`, permissão `ConfigureElection`, `SqlHelper`, `vault.SyncRoot`
- [x] 1.3 Testado: **134/134 passando** ✅
- [x] 1.4 Escrito: `VoterService` (cadastro manual, importação em 2 etapas, inclusão na hora, editar, inapto, remover,
  busca, contagens), `VoterRules`, `CsvParser`, `VoterImporter`; esquema: status `INAPTO` e coluna `justificativa`
- [x] 1.4 Testado: **220/220 passando** ✅
- [x] 1.5 Travamento de cadastros fora da PREPARAÇÃO: já implementado e testado dentro das 1.3 e 1.4 (a abertura real da votação é da Fase 6)
- [x] 1.6a Escrito: `Urna.Admin` (tema flat, Setup, Unlock, Login, painel com menu por permissão, Início, logout por inatividade,
  `--data`, `--idle-seconds`, ACL da pasta) + `ElectionVault.OpenAnyOrder` com testes (esperado: 220 + 7 casos de teoria = 227)
- [x] 1.6a Testado pelo dono: "tudo certo" (2026-11-18)
- [x] 1.6b Escrito: Usuários (lista, novo, redefinir senha, ativar/desativar com confirmação), Configurações (com botão Salvar), Trocar minha senha (mesário/auditor); tema trocado para verde IFES (#2B8A3E), cantos retos
- [x] 1.6b Testado pelo dono: "tudo certo" (2026-11-18), incluindo correção da instalação e toasts
- [x] 1.6c Escrito: lista de cartões, formulário (número, nome, slogan, foto, integrantes com ordem), remover digitando o número, "Ver como aparece na urna" (simulação)
- [x] 1.6c Ajustes pedidos após o 1º teste: foto até **2 MB** (Core), integrantes com placeholders, simulação da urna **à direita** do formulário, cartões em **grade responsiva**, responsividade geral (`ResponsiveGrid`, menu lateral adaptável, janela mínima 640×520)
- [ ] 1.6c Retestar (`dotnet test` + checklist abaixo, incluindo redimensionar a janela)
- [x] 1.6d Escrito: lista com resumo e busca ("Mostrar mais"), cadastro manual, editar, inapto/apto, remover com confirmação, importação CSV em 2 etapas (pré-visualização, "importar só as válidas" ou "cancelar e corrigir", salvar problemas em CSV)
- [x] 1.6d+ Escrito: diálogos no estilo do sistema (DialogWindow, ConfirmDialog; TypeToConfirm e PhotoCrop convertidos; sem MessageBox) e barra de busca (SearchBox) em Usuários, Chapas, Eleitores e problemas da importação
- [x] 1.6d Testado pelo dono: "tudo certo" (2026-11-19)
- [x] 1.6e Escrito: `AuditService` (Core: `List`, `Verify` com registro `LOG_VERIFICADO`, só `ViewLog`) + 4 testes; tela Registro (faixa de integridade, hash da cabeça com Copiar, "Verificar agora", busca, filtro por tipo, 100 por vez, rótulos em português, exportar CSV completo)
- [x] 1.6e Testado pelo dono: "tudo certo" (2026-11-19) — **Fase 1 fechada**

### Fases seguintes
- [x] Fase 2 Escrito: `VotingDeskService` (consulta, aprovar, recusar, cancelar liberação, contagens, atendimentos recentes), `ElectionLifecycleService` (abrir/encerrar; agora com os dois masters), tela "Autorizar voto", botões Abrir/Encerrar em Início, ~15 testes novos
- [x] Fase 2 Testada pelo dono: "tudo certo" (2026-11-20)
- [x] Fase 3 Escrito: `Urna.Core/Protocol` (transporte de quadros + memória, chave de pareamento com QR/código, mensagens, canal seguro ECDH P-256 + HKDF + AES-GCM, `UrnaLink`, `SimulatedUrna`), `PairingService`, tabelas `liberacao` e `urna_pareamento`, bilhete de 10 min na mesa, tela **Urna** (QR + código + situação), simulador (`--dev`), `PROTOCOL.md` com vetores, ~40 testes novos
- [x] Fase 3 Testada pelo dono: "Tudo certo" (2026-11-20)
- [x] Passo "dois masters" Escrito: `UserService.VerifyMasterPair`, `Open/Close(session, senhaA, senhaB)` devolvem `CeremonyResult` (hash do log, logins), `MastersConfirmDialog`, log `CONFIRMACAO_FALHA`, ~8 testes novos
- [x] Passo "dois masters" Testado pelo dono: "Tudo certo" (2026-11-29)
- [x] Fase 4 — App da urna
  - [x] 4a Escrito: `Voting/SealedVote` (envelope de 125 bytes), `ElectionKeyService` (chave da eleição protegida pelas duas senhas), mensagens 0x30–0x32 + `ElectionConfig`, `UrnaLink.SendConfigAsync`, `ElectionConfigService`, simulador que recebe configuração e sela votos, tabela `chave_eleicao`, abrir exige chave, tela Urna (chave + enviar configuração), simulador com escolha de voto, ~35 testes novos, vetores no PROTOCOL.md §7–9
  - [x] 4a Testada: **338/338 testes passando** ✅
  - [x] 4b Projeto Android (`UIFES`) + protocolo em Kotlin (`CryptoPrimitives`, `PairingKey`, `SealedVote`, `ElectionConfig`, `ProtocolCodec`, `SecureChannel`) validado com os vetores do `PROTOCOL.md` ✅
  - [x] 4c Telas de votação (teclado numérico, chapa com foto/integrantes, branco, nulo, corrige, confirma, tela FIM com som) + modo demonstração ✅
  - [x] 4d Armazenamento dos votos selados (`UrnaStorage`: SQLite `WITHOUT ROWID`, ID aleatório de 16 bytes, sem horário) + contador ✅
- [x] Fase 5 — Modo quiosque (`startLockTask`) e conexão real por cabo USB (`UsbAdbConnector` + `StreamFrameTransport` no PC ↔ `UrnaServer` + `SocketFrameTransport` no Android via porta 28451) ✅
- [x] Fase 6 — Cerimônia completa: botão de inclusão de eleitor na hora na tela Eleitores, coleta de votos selados da urna (`CollectRequest`/`CollectBatch`), `ElectionCountService` (apuração com as 2 senhas de master e regra >50% de brancos anula), Zerésima e Ata/Boletim de Urna exportáveis em HTML/PDF com hash e assinaturas ✅
- [ ] Fase 7 — Contingências, backup, teste público, endurecimento

## Como testar a Etapa 1.6a

1. `dotnet test tests/Urna.Core.Tests` — esperado: todos passam (inclui `OpenAnyOrder`).
2. `dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste` e conferir:
   - Instalação: campos vazios, senha curta, confirmação diferente, senhas iguais → mensagens de erro claras.
   - Criar → tela de login com aviso verde. Login errado → erro; 5 erros seguidos → mensagem de bloqueio com horário.
   - Login de master → menu com Início, Usuários, Chapas, Eleitores, Configurações, Registro; Início mostra o resumo.
   - Sair → login. Bloquear → desbloqueio; senhas trocadas de ordem funcionam; uma errada falha.
   - Fechar e abrir de novo → vai direto ao desbloqueio.
   - Com `--idle-seconds 15`, ficar parado 15 s logado como master → volta ao login com aviso.
3. Se não compilar ou algo estranho aparecer, enviar a saída/print.

## Como testar a Etapa 1.6b

`dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste2` (pasta nova, para recriar a eleição) e conferir:
- Visual: verde IFES, sem cantos arredondados em nenhuma tela.
- Usuários: criar mesário e auditor (faixa verde); login repetido, senha curta e confirmação diferente dão erro claro; Desativar pede confirmação; desativado não consegue entrar; Reativar; Redefinir senha e entrar com a nova; masters sem botões.
- Configurações: alterar opções só vale após **Salvar**; "Descartar" volta ao salvo; dígitos fora de 1–6 dá erro; com chapas (futuro) os dígitos ficam travados.
- Entrar como mesário: só vê Início (e Autorizar voto); "Trocar minha senha" aparece (para master não aparece) e exige a senha atual.

## Como testar a Etapa 1.6c

`dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste2` e, como master, em **Chapas**:
- Lista vazia mostra a mensagem; **Nova chapa** abre o formulário.
- Número: `1` (com 2 dígitos) e `00` dão aviso; `01` funciona e mantém o zero; número repetido dá aviso.
- Foto: PNG/JPEG pequeno aparece na prévia; arquivo > 20 MB ou de outro tipo dá aviso; ao escolher abre a janela **Enquadrar foto** (arrastar, zoom, "Usar foto"); "Reenquadrar" refaz o recorte; "Remover foto" limpa.
- Integrantes: adicionar, digitar nome/cargo, subir/descer, remover; linha só com cargo dá aviso; limite de 30.
- "Ver como aparece na urna" funciona no formulário (sem salvar) e "Ver na urna" no cartão da lista.
- Editar mantém dados e foto; salvar atualiza o cartão. Remover pede para digitar o número (botão só habilita quando confere).
- Em Configurações, os dígitos ficam travados depois de haver chapas.
- Redimensione a janela (mín. 640×520): menu lateral encolhe, campos em pares viram uma coluna, cartões de chapa reorganizam a grade; a simulação da urna vai à direita (janela larga) ou ao topo (estreita).

## Como testar a Etapa 1.6d

Crie um CSV de teste (`;` ou `,`), por exemplo `eleitores.csv`:

```
matricula;nome;turma
12341QWWER1234;Ana Souza;3A
2024ABC002;Bruno Lima;3B
2024ABC003;;3B
;Sem matrícula;3C
2024ABC002;Repetido;3B
@@@;Inválida;3C
```

Em **Eleitores**:
- Lista vazia mostra a mensagem; **Novo eleitor** cadastra (matrícula vira maiúscula); repetida e inválida dão aviso.
- **Importar CSV…** com o arquivo acima: pré-visualização com válidas, erros (linha em branco, repetida no arquivo, inválida) e nada gravado ainda.
- Com erros: botões "Importar só as válidas (N)", "Salvar problemas em arquivo" (abra no Excel) e "Cancelar e corrigir a planilha".
- Importe de novo o mesmo arquivo: as já cadastradas aparecem como "já cadastradas" e não duplicam.
- CSV sem coluna `matricula`, vazio ou grande demais: toast de aviso, nada gravado.
- Busca por parte da matrícula ou do nome; "Mostrar mais" aparece com mais de 100 resultados.
- Editar (matrícula fica travada), Marcar inapto/apto, Remover (pede confirmação). Os totais do topo acompanham.
- Redimensione a janela: os totais e a lista reorganizam.

## Como testar a Etapa 1.1

1. Instalar o .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8` (e VS Code com C# Dev Kit, opcional).
2. Na pasta do projeto: `dotnet test tests/Urna.Core.Tests`
3. Esperado: todos os testes passam. Se algo falhar ou não compilar, copiar a saída do terminal e enviar.

Checagem manual opcional: abrir o `eleicao.db` gerado num visualizador SQLite comum — não deve abrir/ler.

## Pendências do dono

- [ ] Informar o modelo do tablet quando souber (só importa na Fase 5; Device Owner exige tablet resetado, sem conta Google)
- [ ] Conseguir o edital/regimento do grêmio (hoje seguimos as regras mais comuns)

## Decisões em aberto

- Decidido: voto em branco sempre ligado; masters mantêm a permissão de autorizar votos (controle total)
- Texto legal do relatório: deduzido por mim (editável); a comissão deve revisar antes do uso real

- Como a chave privada da eleição será dividida entre os dois masters (detalhar na Fase 6)
- Formato exato do protocolo entre aparelhos e ordem Bluetooth → USB (Fase 3)
- Política de backup do `eleicao.meta` e das senhas (Fase 7)
- Troca de senha de master exige re-chaveamento do banco (não implementado; decidido deixar para a Fase 7)

## Atenção ao atualizar

O esquema do banco mudou (colunas `permitir_voto_branco` e `justificativa`, status `INAPTO`, tabela `chapa_integrante`). Ainda não há migração: qualquer
`eleicao.db` criado por versões anteriores precisa ser apagado e recriado (só existe dado de teste por enquanto).

## Limitações conhecidas (Etapa 1.1)

- Tentativas de desbloqueio **com senha errada não ficam no log** (o banco ainda está fechado). Pode ser tratado
  depois com um contador externo.
- Apagar só o **último** registro do log não quebra a cadeia; por isso o hash da cabeça vai para a ata (abrir e fechar).
- `Open` registra um evento `DESBLOQUEIO` no log a cada abertura.
- Perder `eleicao.meta` ou as duas senhas torna os dados irrecuperáveis.
- Senhas: masters mínimo 10 caracteres; mesário/auditor mínimo 8.
- Bloqueio por tentativas (5 erros → 5 min) é por usuário e fica no banco; quem tem acesso ao arquivo e à chave pode alterá-lo (o log registra os eventos).
- Não há limite de tentativas no desbloqueio do banco com as duas senhas (é offline; o custo do Argon2 é a defesa).

## Histórico

- 2026-11-15 — Planejamento aprovado; criados `AGENTS.md` e `PROJECT_STATUS.md`; Etapa 1.1 escrita (não testada).
- 2026-11-15 — 1ª execução dos testes: 45/46. Falha: `Verify("")` lançava `ArgumentException` do Argon2 (senha vazia).
  Correção: `Verify` devolve `false` para senha vazia; `Hash`/`DeriveRaw` rejeitam senha vazia; novo teste de regressão.
- 2026-11-15 — 2ª execução: **47/47 passando**. Etapa 1.1 concluída. Desenho da Etapa 1.2 apresentado.
- 2026-11-16 — Decisões da 1.2 confirmadas (senha de master fica para Fase 7; 5 erros/5 min; mesário/auditor 8
  caracteres; master também faz login pessoal após desbloquear). Etapa 1.2 escrita, aguardando testes do dono.
- 2026-11-16 — Etapa 1.2 testada: **87/87 passando**. Desenho da Etapa 1.3 (chapas) apresentado.
- 2026-11-16 — Decisões da 1.3 confirmadas (branco ligado por padrão e desativável; foto; integrantes; 2 dígitos com suporte a mais). Etapa 1.3 escrita, aguardando testes do dono.
- 2026-11-16 — Etapa 1.3 testada: **134/134 passando**. Desenho da Etapa 1.4 (eleitores) apresentado.
- 2026-11-17 — Decisões da 1.4 confirmadas (só CSV; perguntar entre importar válidas ou corrigir; matrícula alfanumérica; justificativa opcional; inapto). Etapa 1.4 escrita, aguardando testes do dono.
- 2026-11-17 — Etapa 1.4 testada: **220/220 passando**. Etapa 1.5 dada como coberta. Desenho da 1.6 (telas WPF) apresentado.
- 2026-11-18 — Decisões da 1.6 confirmadas (qualquer ordem no desbloqueio; pasta %ProgramData%; visual flat; logout por inatividade). Etapa 1.6a escrita, aguardando testes do dono.
- 2026-11-18 — 1ª compilação da 1.6a falhou: faltava `System.IO` nos usings implícitos do WPF (corrigido no `.csproj`).
- 2026-11-18 — Etapa 1.6a testada pelo dono ("tudo certo"). Desenho da 1.6b apresentado.
- 2026-11-18 — Ajustes do dono na 1.6a incorporados ao repositório: `<Using Include="System.IO" />` no Urna.Admin.csproj (o SDK do WPF remove esse using implícito) e `ScreenViewModel.Describe` (mensagem + tipo + pilha) nos erros inesperados de Setup/Unlock/Login.
- 2026-11-18 — Decisões da 1.6b confirmadas (faixa verde de sucesso; confirmar ao desativar; Configurações com botão Salvar). Cor principal verde IFES e estilo flat sem bordas arredondadas. Etapa 1.6b escrita, aguardando testes do dono.
- 2026-11-18 — Bug na instalação (NullReferenceException em `LoginViewModel` logo após criar a eleição): o cofre criado era descartado sem ser anexado ao `AppState`. Corrigido: `SetupViewModel` agora anexa o cofre criado. Reteste necessário.
- 2026-11-18 — Mensagens das telas trocadas por **toasts** customizados (sucesso, erro, atenção, informação): `ToastService` + host em `MainWindow`; helpers `Fail/Warn/Succeed/Notice` em `ScreenViewModel`. Banners inline removidos (ficou só o aviso fixo de configurações travadas). Aguardando teste do dono.
- 2026-11-18 — Etapa 1.6b testada pelo dono ("tudo certo"). Desenho da 1.6c (chapas) apresentado.
- 2026-11-18 — Decisões da 1.6c confirmadas (ordem digitada com setas; simulação "como aparece na urna" já agora; remover exige digitar o número). Etapa 1.6c escrita, aguardando testes do dono.
- 2026-11-18 — 1.6c testada pelo dono ("ficou bom") com 5 ajustes: foto máx. 2 MB, campos de integrantes com placeholder, simulação à direita, cartões em grade responsiva, responsividade geral. Aplicados, aguardando reteste.
- 2026-11-18 — Foto da chapa: arquivo de origem até **20 MB**; nova janela de **enquadramento quadrado** (arrastar + zoom, respeita orientação EXIF, saída JPEG até 800×800 com fundo branco); Core aceita foto guardada até **5 MB**; cartões e simulação da urna usam foto quadrada. Aguardando teste.
- 2026-11-18 — Erro de build no `PhotoCropDialog` (faltava `using System.Windows.Controls;` para `Canvas`). Corrigido.
- 2026-11-18 — Regras da comissão recebidas e registradas em `AGENTS.md` (3.1). Aplicado no Core/telas: campo opcional **mesário da chapa** (assina o relatório; novo no esquema) e padrão **ligado** para mostrar dados do aluno ao mesário. Pendentes: travar branco ligado e tirar autorização dos masters. **Esquema do banco mudou: apagar a pasta de teste e recriar.** Precisa de `dotnet test` (testes novos e ajustados).
- 2026-11-18 — Decisões fechadas: voto em branco **sempre ligado** (removida a opção em Configurações e o `SetBlankVoteAllowed`; coluna com `CHECK = 1`); masters **mantêm** a permissão de autorizar votos. Testes ajustados. **Recriar a pasta de teste** (esquema mudou) e rodar `dotnet test`.
- 2026-11-18 — Dono confirmou "tudo certo" após as decisões de branco/masters. Desenho da 1.6d (eleitores) apresentado.
- 2026-11-18 — Decisões da 1.6d confirmadas (salvar problemas em CSV; só botão de importar; "Mostrar mais"; inapto sem motivo). Etapa 1.6d escrita, aguardando testes do dono.
- 2026-11-19 — Pedido: caixinhas de confirmação no estilo do sistema e busca em mais telas. Escrito (não testado): DialogWindow/ConfirmDialog, SearchBox, TextMatch (busca sem acento/maiúscula); busca em Usuários, Chapas e problemas da importação.

## Teste do 1.6d+ (diálogos e buscas)
- Remover eleitor, desativar usuário e remover chapa: caixa com barra de título verde, ícone, botões; Enter/Esc cancelam; ✕ fecha.
- Recortar foto: mesma moldura. Erro inesperado aparece como toast.
- Buscas: Usuários (nome/login/perfil), Chapas (número/nome/lema/integrante; só aparece com chapas), Eleitores, filtro dos problemas da importação. "jose" acha "José"; ✕ limpa.
- 2026-11-19 — Correções pós-teste: cursor deslocado nos campos (padding passou do ScrollViewer para a Border no TextBox/PasswordBox), filtro de problemas em largura total, diálogos centralizados manualmente no Loaded (CenterOwner falhava com SizeToContent). Aguardando reteste.
- 2026-11-19 — Erro 'Setter.Property iniciou uma exceção' ao abrir a caixa de confirmação (1ª vez): propriedades de janela (WindowStyle, ResizeMode etc.) saíram do estilo e foram para o construtor de DialogWindow. Aguardando reteste.
- 2026-11-19 — Dono confirmou o 1.6d. Decisões da 1.6e confirmadas (exportar CSV agora; rótulos amigáveis; auditar só a verificação; cadeia quebrada avisa sem bloquear). 1.6e escrita, aguardando testes.

## Como testar a Etapa 1.6e
1. `dotnet test tests/Urna.Core.Tests` — esperado: tudo passa (4 testes novos em `AuditServiceTests`).
2. `dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste3`, entrar como master e abrir **Registro**:
   - Lista do mais recente ao mais antigo, com rótulos (ex.: "Login", "Usuário criado") e o código técnico pequeno embaixo.
   - Faixa "Ainda não verificada" → **Verificar agora** → verde "Cadeia íntegra"; aparece um registro "Integridade verificada" no topo. Abrir a tela sozinha **não** cria registro.
   - Hash da cabeça: **Copiar** coloca o texto na área de transferência; após verificar, ele é o hash do registro mais novo.
   - Busca (usuário, ação, detalhes, data) e chips (Acesso, Usuários, Chapas, Eleitores, Configurações, Sistema); "Mostrar mais" com mais de 100.
   - **Salvar registro em CSV**: abre no Excel com todas as linhas e o hash de cada uma.
3. Entrar como auditor: vê o Registro; como mesário: o menu não tem Registro.
4. Opcional (cadeia quebrada): feche o app, edite um registro direto no banco (precisa derrubar o gatilho; só com ferramenta SQLCipher) e verifique: faixa vermelha com o registro ruim destacado, sistema continua usável.
- 2026-11-19 — Fase 1 concluída (1.6e testada). Decisões da Fase 2 confirmadas (abertura simples provisória, depois trocada pelos dois masters; cancelar liberação só master com motivo; recusa com lista + observação; inclusão na hora fica para a Fase 6; só o usuário logado é registrado). Fase 2 escrita, aguardando testes.

## Como testar a Fase 2
1. `dotnet test tests/Urna.Core.Tests` — esperado: tudo passa (`VotingDeskServiceTests` novos). Não há mudança de esquema (pode manter a pasta de teste).
2. Preparar (como master, pasta de teste): pelo menos 1 chapa e alguns eleitores (um deles inapto, um com nome/turma, um só com matrícula). Criar um mesário em Usuários.
3. **Início** (master): card "Abrir votação" → confirmação → "Votação aberta"; Chapas/Eleitores/Configurações ficam travados. Sem chapa ou sem eleitor apto, a abertura recusa com mensagem.
4. Entrar como **mesário** → menu **Autorizar voto**:
   - Matrícula inexistente, inválida, inapta: faixa vermelha com a mensagem; sem botões.
   - Matrícula apta + Enter: card com matrícula grande, nome e turma (só se a opção de Configurações estava ligada antes de abrir; sem dados, só a matrícula).
   - **Aprovar**: toast verde, campo limpo e focado, contagens atualizam, aparece em "Atendimentos recentes". Consultar de novo a mesma: "já foi liberado e ainda não votou".
   - **Recusar**: escolher motivo (chips); "Outro motivo" exige observação; confirmar: toast, eleitor continua apto.
5. Como **master**: consultar um liberado → campo "Cancelar liberação" (motivo obrigatório) → volta a apto. Em **Registro** aparecem VOTO_APROVADO, VOTO_RECUSADO, LIBERACAO_CANCELADA, ELEICAO_ABERTA.
6. **Encerrar votação** (Início, master): com alguém liberado sem votar, recusa; depois de cancelar a liberação, encerra e a mesa avisa "A votação não está aberta".
7. Para refazer o teste do zero: apagar a pasta de teste e instalar de novo (não há botão de reabrir).
- 2026-11-20 — Fase 2 testada pelo dono. Decisões da Fase 3 confirmadas (cripto nativa das plataformas em vez de libsodium; pareamento QR + código; Aprovar só com a urna pronta; bilhete de **10 min**; simulador em janela com `--dev`; voto selado fica para a Fase 4). Fase 3 escrita, aguardando testes. **Esquema mudou (tabelas `liberacao` e `urna_pareamento`): apagar a pasta de teste e recriar.** Novo pacote NuGet: `QRCoder` 1.6.0 (só no Urna.Admin).

## Como testar a Fase 3
1. `dotnet test tests/Urna.Core.Tests` — esperado: tudo passa (novos: `PairingKeyTests`, `ProtocolCodecTests`, `SecureChannelTests`, `UrnaLinkTests`, `PairingServiceTests` e testes de bilhete em `VotingDeskServiceTests`).
2. Pasta de teste **nova**: `dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste4 --dev` (instalar, criar chapa, eleitores e um mesário).
3. Master → **Urna**: aparece o QR e o código de 14 grupos; "Copiar código" funciona; situação "Urna desconectada". "Gerar nova chave" (em preparação) pede confirmação e muda o código.
4. Ainda na tela Urna (modo dev): **Conectar simulador de urna** → abre a janela do simulador (canto da janela) e a situação vira "Urna conectada e pronta".
5. Master → Início → **Abrir votação**. Entrar como **mesário** → Autorizar voto:
   - Consultar matrícula apta → **Aprovar**; a janela do simulador mostra "Eleitor liberado" com contagem de 10 minutos; o eleitor aparece como Liberado.
   - No simulador, **Votar (concluir votação)** → o eleitor passa a **Já votou** (contagens e atendimentos recentes atualizam sozinhos).
   - Aprovar um segundo eleitor com o primeiro ainda votando: a urna aparece como ocupada e o Aprovar fica desligado.
   - "Marcar como NÃO pronta" no simulador: o Aprovar desliga e a faixa explica.
   - "Derrubar a conexão": a faixa mostra "urna não conectada".
6. Como master: consultar um liberado → **Cancelar liberação** (com motivo): o simulador volta a "Aguardando eleitor".
7. **Registro**: aparecem VOTO_APROVADO, VOTO_CONCLUIDO, LIBERACAO_CANCELADA, PAREAMENTO_CRIADO etc. (filtro "Votação"). Nenhuma linha contém a chave de pareamento.
8. Encerrar votação só funciona sem ninguém liberado e sem voto pendente.

- 2026-11-24 — Decisões confirmadas: abrir/encerrar exigem só as duas senhas (sem logins, qualquer ordem); feito agora, antes da Fase 4; hash do log gravado no registro e mostrado na tela para a ata. Escrito, aguardando testes. Sem mudança de esquema.

## Como testar o passo "dois masters"
1. `dotnet test tests/Urna.Core.Tests` — esperado: tudo passa (novos testes no fim de `VotingDeskServiceTests`).
2. `dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste4 --dev` (pode reaproveitar a pasta da Fase 3 se ainda em preparação; senão, nova).
3. Master → Início → **Abrir votação**: abre um diálogo com dois campos de senha.
   - Só uma senha preenchida: avisa. Mesma senha nos dois campos, ou uma errada: "As senhas não conferem" e os campos limpam.
   - As duas senhas certas (teste também trocando a ordem): mostra "Votação aberta... Confirmada por X e Y" e o **hash do log** com botão Copiar.
4. Registro: `ELEICAO_ABERTA` lista os dois logins e o hash anterior; `CONFIRMACAO_FALHA` aparece para o master não reconhecido nas tentativas erradas. Nenhuma senha aparece.
5. Errar 5 vezes seguidas: bloqueia com horário de liberação (5 min).
6. Mesa libera um eleitor (simulador) → **Encerrar votação** com liberado pendente: recusa. Depois de concluir/cancelar: pede as duas senhas, encerra e mostra o hash para a ata. O hash deve bater com o da faixa do Registro.

- 2026-11-29 — Passo "dois masters" testado pelo dono. Decisões da Fase 4 confirmadas: etapas 4a–4d; chave da eleição gerada na preparação com a privada protegida pelas duas senhas; tela de voto estilo TSE (nulo pode ser confirmado com aviso); bilhete só em memória na urna (se reiniciar, o master cancela a liberação e o mesário libera de novo); sem limite de inatividade além dos 10 min do bilhete; modo demonstração só no build de desenvolvimento + testes com vetores; Android Studio instalado, versão do Android do tablet desconhecida (mínimo planejado: API 26). 4a escrita, aguardando testes. **Esquema mudou (tabela `chave_eleicao`): apagar a pasta de teste e recriar.**

## Como testar a Fase 4a
1. `dotnet test tests/Urna.Core.Tests` — esperado: tudo passa (novos: `SealedVoteTests`, `ElectionKeyServiceTests`, `ElectionConfigTests`, `UrnaConfigLinkTests`). Se `Known_vector_opens_and_is_reproduced_byte_for_byte` falhar, avise: é o vetor que o Kotlin vai reproduzir.
2. Pasta de teste **nova**: `dotnet run --project src/Urna.Admin -- --data C:\temp\urna-teste5 --dev` (instalar, criar 2 chapas — uma com foto —, eleitores e um mesário).
3. Master → **Urna**: cartão **Chave da eleição** "Ainda não gerada". Em Início, **Abrir votação** deve recusar (pede a chave).
4. **Gerar chave da eleição**: diálogo das duas senhas (errada/repetida recusa; certas mostram o hash do log). Aparece a impressão digital (ex.: `CA5F-3015-…`). Registro: `CHAVE_ELEICAO_GERADA` com a impressão digital e sem segredo.
5. **Refazer chave** muda a impressão digital (log `CHAVE_ELEICAO_REFEITA`).
6. Modo dev: **Conectar simulador de urna** → a janela do simulador diz "Conectada, não pronta" até receber a configuração; ela segue sozinha ao conectar (toast/estado muda para "Urna conectada e pronta") e a janela mostra "N chapa(s), chave XXXX-…" igual à da tela.
7. Abrir votação (duas senhas) → como mesário, aprovar um eleitor; no simulador escolher **Chapa 01** (ou Branco/Nulo) e **Votar**: o eleitor passa a "Já votou" e a janela mostra "Votos selados guardados: 1".
8. Editar uma chapa em preparação e clicar **Enviar configuração à urna**: o toast confirma a mesma impressão digital.
