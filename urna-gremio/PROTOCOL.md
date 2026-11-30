# PROTOCOL.md — Protocolo notebook ↔ urna (versão 1)

Referência para o porte em Kotlin (Fase 4). A implementação de referência está em `src/Urna.Core/Protocol/`; os testes em
`tests/Urna.Core.Tests/ProtocolTests.cs` trazem vetores de teste (valores fixos) que o código Kotlin deve reproduzir.

O protocolo **não depende do meio**: Bluetooth (RFCOMM) e USB só precisam entregar **quadros** (blocos de bytes com início e fim
bem definidos), em ordem e sem perdas. Quem implementa o meio cuida da moldura (por exemplo, prefixo de 4 bytes com o tamanho).
Nenhuma mensagem carrega matrícula, nome ou qualquer dado do eleitor.

## 1. Papéis

- **Initiator:** o notebook. **Responder:** a urna.
- Os dois conhecem a **chave de pareamento** (32 bytes), levada à urna pelo QR (`URNA1:` + 56 caracteres) ou pelo código digitável.

## 2. Chave de pareamento e códigos

- 32 bytes aleatórios.
- Código: `dados = chave (32) + SHA-256(chave)[0..3] (3 bytes)` = 35 bytes → Base32 Crockford (`0123456789ABCDEFGHJKMNPQRSTVWXYZ`),
  sem preenchimento, 56 caracteres, mostrados em 14 grupos de 4 separados por `-`.
- QR: `"URNA1:"` + os 56 caracteres sem hífen.
- Leitura tolera minúsculas, espaços, hífens e `O→0`, `I/L→1`. A verificação (3 bytes) precisa bater.
- **Vetor:** chave `00 01 02 … 1F` → `000G-40R4-0M30-E209-185G-R38E-1W81-24GK-2GAH-C5RR-34D1-P70X-3RFP-63ED`.

## 3. Aperto de mão (2 quadros)

Primitivos: ECDH **P-256**, **HKDF-SHA256**, **HMAC-SHA256**, **AES-256-GCM** (tag de 16 bytes).

```
authKey = HKDF-SHA256(ikm = chavePareamento, salt = (vazio), info = "urna1 auth", L = 32)
```

Hello (tipo `H`=0x48 do notebook, `R`=0x52 da urna):

```
hello = tipo (1) | versão (1) = 0x01 | chavePública (64: X 32 bytes || Y 32 bytes, big-endian) | nonce (16 aleatórios) | MAC (32)
MAC   = HMAC-SHA256(authKey, corpo || vinculo)       # corpo = os 82 primeiros bytes do hello
vinculo (notebook) = vazio
vinculo (urna)     = hello inteiro do notebook (todos os 114 bytes)
```

1. O notebook envia `helloI`. A urna confere tipo, versão e MAC (tempo constante); se falhar, **descarta e fecha**.
2. A urna envia `helloR`. O notebook confere do mesmo modo (com o `vinculo` = `helloI`).
3. Segredo: `shared = ECDH(minhaPrivada, públicaDoOutro)` (coordenada X, 32 bytes).
4. `transcript = SHA-256(helloI || helloR)`.
5. `chaves = HKDF-SHA256(ikm = shared, salt = chavePareamento, info = "urna1 keys" || transcript, L = 64)`.
   - `chaves[0..32)`: notebook → urna; `chaves[32..64)`: urna → notebook.

## 4. Registro (mensagem cifrada)

```
quadro = contador (8, big-endian) | texto cifrado (n ≥ 1) | tag (16)
nonce  = 00 00 00 00 | contador (8)          # 12 bytes
AAD    = contador (8 bytes)
```

- Cada direção tem seu contador, começando em 0 e subindo de 1 em 1 a cada mensagem.
- O receptor exige que o contador seja **exatamente** o esperado: repetição, salto ou reordenação encerram a sessão.
- Tag inválida encerra a sessão. Tamanho máximo do quadro: 70 KiB.

## 5. Mensagens (texto claro antes de cifrar)

Primeiro byte = tipo. Inteiros em **big-endian**. `bilhete` = 16 bytes aleatórios.

| Tipo | Nome | Sentido | Campos |
|---|---|---|---|
| 0x01 | Ping | notebook → urna | (vazio) |
| 0x02 | Status | urna → notebook | estado (1): 0 não pronta, 1 pronta, 2 votando |
| 0x10 | Authorize | notebook → urna | bilhete (16), validadeSegundos (int32) |
| 0x11 | AuthorizeAck | urna → notebook | bilhete (16), aceito (1: 0/1), motivo (1) |
| 0x12 | Cancel | notebook → urna | bilhete (16) |
| 0x13 | CancelAck | urna → notebook | bilhete (16), estavaAtivo (1: 0/1) |
| 0x20 | VoteDone | urna → notebook | bilhete (16), tamanhoEnvelope (int32), envelope (n ≤ 65536) |
| 0x21 | VoteDoneAck | notebook → urna | bilhete (16) |
| 0x30 | ConfigStart | notebook → urna | tamanhoTotal (int32, 1 a 33554432), sha256 (32) |
| 0x31 | ConfigChunk | notebook → urna | deslocamento (int32), tamanho (int32 ≤ 32768), dados (n) |
| 0x32 | ConfigResult | urna → notebook | aceito (1: 0/1), motivo (1), impressãoDigital (32; zeros se recusou) |
| 0x40 | CollectRequest | notebook → urna | (vazio) |
| 0x41 | CollectBatch | urna → notebook | totalVotos (int32), indiceInicial (int32), quantidadeLote (int32 ≤ 200), envelopes (quantidadeLote × 125 bytes) |

Motivos de recusa: 0 nenhum, 1 ocupada, 2 não pronta, 3 bilhete inválido.
Motivos de recusa da configuração: 0 nenhum, 1 incompleta (faltou pedaço ou o SHA-256 não confere), 2 malformada, 3 ocupada (eleitor votando).

**Vetor:** `Authorize(bilhete = 01 02 … 10, validade = 600)` →
`10 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 00 00 02 58`.

## 6. Regras de comportamento

- A urna aceita **uma** liberação por vez. Com um bilhete ativo, outra `Authorize` é recusada (`ocupada`); sem estar pronta, recusa `não pronta`.
- O bilhete vale pelos segundos informados (o notebook usa **10 minutos**); a urna conta o prazo no próprio relógio e o descarta ao expirar.
- Votar consome o bilhete e dispara `VoteDone`. A urna **não guarda o bilhete junto do voto** (sigilo): só em uma lista de usados, sem horário.
- O notebook responde `VoteDoneAck`; só ele liga bilhete a matrícula.
- `Ping` a cada 5 s serve de keep-alive; qualquer erro de protocolo ou queda do meio encerra a sessão (a urna volta a esperar um novo aperto de mão).
- O **envelope de `VoteDone` vai sempre vazio** (tamanho 0): o voto selado **fica na urna** e nunca viaja junto do bilhete (sigilo). O campo existe só por compatibilidade com a versão 1.

## 7. Configuração da eleição (Fase 4a)

A urna só fica **pronta** (`Status = 1`) depois de aceitar uma configuração. O notebook envia: `ConfigStart(tamanhoTotal, sha256)` e depois `ConfigChunk`s
**em ordem e sem lacunas** (deslocamento = bytes já enviados; até 32 KiB cada). Quando completa, a urna confere o SHA-256, valida o conteúdo e responde `ConfigResult`
(aceito + SHA-256 da chave pública carregada, que o notebook compara) e um `Status`. Recebida durante uma votação, é recusada (`ocupada`). Pode ser reenviada
(substitui a anterior). O notebook reenvia ao conectar e ao abrir a votação.

Conteúdo (`ElectionConfig`, inteiros em big-endian; `texto` = comprimento (uint16 ≤ 2000) + UTF-8 estrito):

```
versão (1) = 1 | dígitos (1: 1 a 6) | chavePública (64: X||Y) | nomeEleição (texto)
chapas (uint16 ≥ 1) × [ número (texto, exatamente "dígitos" algarismos, único) | nome (texto, não vazio) | slogan (texto)
                        | tamanhoFoto (int32 ≤ 8 MiB) | foto (JPEG/PNG; 0 bytes = sem foto)
                        | integrantes (1) × [ nome (texto) | cargo (texto) ] ]
```
Nada pode sobrar depois do último byte. Número digitado que não está nas chapas = voto **nulo**.

**Vetor** (2 dígitos, chave pública do vetor do voto selado abaixo): 162 bytes, SHA-256 `09be7e69…e41d` — hex completo em `SealedVoteTests.cs` (`Vectors.Config`).

## 8. Voto selado (Fase 4a)

A urna guarda cada voto como um **envelope de 125 bytes** (tamanho sempre igual), só abrível com a chave privada da eleição (as duas senhas dos masters, na apuração).

```
envelope = versão (1) = 1 | chavePúblicaTemporária (64: X||Y, P-256) | nonce (12) | textoCifrado (32) | tag (16)
texto claro (32) = versão (1) = 1 | tipo (1: 1 chapa, 2 branco, 3 nulo) | nDígitos (1) | dígitos ASCII (6, zeros no resto) | enchimento aleatório (23)
segredo  = ECDH P-256 (temporária × pública da eleição) → só a coordenada X (32 bytes)
fp       = SHA-256(chavePúblicaEleição)                     (64 bytes X||Y)
chave    = HKDF-SHA256(ikm = segredo, salt = fp, info = "urna1 vote" || chavePúblicaTemporária, 32 bytes)
cifra    = AES-256-GCM(chave, nonce, textoClaro, AAD = versão || chavePúblicaTemporária || fp), tag de 16 bytes
```
Regras: voto em chapa tem 1 a 6 dígitos; branco e nulo têm 0 dígitos. Chave temporária e nonce novos a cada voto. A impressão digital curta mostrada na tela é `SHA-256(chavePública)[0..8]` em hexa, em grupos de 4 (`CA5F-3015-4A8F-7C61`).
A urna **não guarda horário nem ordem** junto dos votos e **nunca** guarda o bilhete junto do voto.

**Vetor** (chave privada da eleição = bytes `01..20`; temporária = bytes `21..40`; nonce = `00..0B`; enchimento = `50..66`; voto na chapa `"07"`):

- chave pública da eleição: `515c3d6eb9e396b904d3feca7f54fdcd0cc1e997bf375dca515ad0a6c3b4035f4536be3a50f318fbf9a5475902a221502bef0d57e08c53b2cc0a56f17d9f9354`
- fp: `ca5f30154a8f7c61be95000c3842be20363b9ac6a7708c3a1e8239b42ba64335`
- chave pública temporária: `1f140146bfb1b251f84f4ddbe0d4cdcfd77afd984a9520e35794021f8312bb9eec995a08b1fa7704df3dcc0b50a9665263fb7711f95f9f8a449c5096e47c892b`
- texto claro: `010102303700000000505152535455565758595a5b5c5d5e5f60616263646566`
- envelope: `011f140146bfb1b251f84f4ddbe0d4cdcfd77afd984a9520e35794021f8312bb9eec995a08b1fa7704df3dcc0b50a9665263fb7711f95f9f8a449c5096e47c892b000102030405060708090a0b35399604598de14e52062bdfd8880da5200d12e2a8073317c7c73e0c13fae5604624b9abbcf90daeaeb64a991c1c84a4`

## 9. Chave da eleição no notebook

Par P-256 gerado na preparação (tela Urna), com as senhas dos dois masters. A privada (32 bytes) é cifrada com AES-256-GCM (AAD = chave pública) por uma chave derivada de
`Argon2id(senha do master de menor id, salt1) || Argon2id(senha do outro, salt2)` → HKDF-SHA256 (sal próprio, contexto `urna-gremio/election-key-wrap/v1`). Fica na tabela `chave_eleicao`
(dentro do banco criptografado). Abrir a votação exige a chave gerada.
