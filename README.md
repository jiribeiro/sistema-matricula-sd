# Sistema de Matrícula em Disciplinas

Trabalho final de Sistemas Distribuídos (FURB).

Alunos disputam vagas limitadas em turmas. Cada pedido de matrícula reserva uma vaga,
cobra a taxa de matrícula num gateway de pagamento lento e instável e, no fim,
confirma ou desfaz tudo. São 3 microsserviços em 2 linguagens (C# e Java), que conversam
por mensageria assíncrona e usam serviços de nuvem da AWS, emulados localmente pelo MiniStack.

## Como subir o ambiente

### Pré-requisitos

- **Docker Desktop** instalado e aberto.
- **Git**. Para rodar os scripts de [demo/](demo) no Windows, use o Git Bash.
- **Portas livres:** 3000 (tela), 4566 (MiniStack), 5441 a 5443 (bancos), 8080 (Matrícula) e 8082 (Turmas).

### 1. Baixar o código

```sh
git clone https://github.com/jiribeiro/sistema-matricula-sd.git
cd sistema-matricula-sd
```

### 2. Subir tudo

```sh
docker compose up -d --build
```

Na primeira vez leva alguns minutos, porque baixa as imagens e compila os 3 serviços. O comando sobe, nesta ordem:

1. O **MiniStack**, que emula a AWS na porta 4566.
2. O **init**, que roda o [infra/init.sh](infra/init.sh): cria as filas, as DLQs, o tópico, o bucket e os segredos, e termina.
3. Os **3 bancos** Postgres, já com as tabelas.
4. Os **3 serviços**: Matrícula, Turmas e as 2 réplicas do Financeiro.
5. O **front-end**.

### 3. Conferir que subiu

```sh
docker compose ps
```

Tudo deve estar `Up`, menos o `init`, que aparece como `Exited (0)`. É normal: ele só cria a infraestrutura e termina.

### 4. Usar

- Abra a tela em **http://localhost:3000**.
- O banco começa **sem turmas**: crie uma turma pela tela e depois faça uma matrícula.
- Para acompanhar os logs dos serviços:

```sh
docker compose logs -f matricula turmas financeiro
```

### 5. Desligar

```sh
docker compose down       # desliga e mantém os dados
docker compose down -v    # desliga e apaga tudo (bancos e filas)
```

## Fluxo principal

1. O aluno faz `POST /matriculas`, e a API responde **202 Accepted** com o id do pedido.
2. A **Matrícula** manda `ReservarVaga` para o **Turmas**, que reserva a vaga (ou recusa por falta de vaga).
3. Com a vaga reservada, a Matrícula manda `CobrarTaxa` para o **Financeiro**, que chama o gateway de pagamento.
4. Se a cobrança for aprovada dentro do prazo, a matrícula é **confirmada**. Se for recusada, ou se o prazo
   vencer, ela é **cancelada**, e a vaga volta para a turma.
5. A Matrícula publica `MatriculaConfirmada` ou `MatriculaCancelada`, consumido pelo **Turmas** (efetiva
   ou libera a reserva) e pelo **Financeiro** (emite o comprovante para o aluno no S3).

Os três elementos que o enunciado exige:

| Elemento | Onde está |
|---|---|
| Transação distribuída com compensação | Saga reserva → cobrança → confirmação. Se a cobrança falha, a vaga é liberada. Se a cobrança chega depois do prazo, ela é estornada. |
| Dependência lenta ou instável | Gateway de pagamento simulado no Financeiro, com latência e taxa de falha configuráveis |
| Evento com vários interessados | `MatriculaConfirmada` e `MatriculaCancelada`, publicados uma vez no SNS e consumidos por Turmas e Financeiro |

## Arquitetura

```mermaid
flowchart LR
    Aluno((Aluno)) -- "POST /matriculas<br/>GET /matriculas/{id}" --> M

    subgraph Serviços
        M["Matrícula<br/>C# · orquestrador"]
        T["Turmas<br/>Java"]
        F["Financeiro<br/>C#"]
    end

    subgraph Bancos["PostgreSQL (um por serviço)"]
        DM[(db-matricula)]
        DT[(db-turmas)]
        DF[(db-financeiro)]
    end

    subgraph AWS["AWS (MiniStack)"]
        MSG{{"SQS + SNS<br/>mensageria"}}
        S3[(S3<br/>comprovantes)]
        SM[[Secrets Manager<br/>senhas dos bancos]]
    end

    M --- DM
    T --- DT
    F --- DF

    M <--> MSG
    T <--> MSG
    F <--> MSG

    F --> S3
    M -.-> SM
    T -.-> SM
    F -.-> SM
```

### Serviços

| Serviço | Linguagem | Papel | Consome | Publica |
|---|---|---|---|---|
| [Matrícula](servicos/matricula) | C# (.NET 10) | API de entrada e orquestrador da saga | fila `matricula` | `ReservarVaga`, `CobrarTaxa`, `EstornarCobranca`, `MatriculaConfirmada`, `MatriculaCancelada` |
| [Turmas](servicos/turmas) | Java 17 | Dono das vagas | fila `turmas` | `VagaReservada`, `VagaRecusada` |
| [Financeiro](servicos/financeiro) | C# (.NET 10) | Cobra a taxa no gateway simulado e emite o comprovante no S3 | fila `financeiro` | `CobrancaAprovada`, `CobrancaRecusada` |

### Mensageria

- **Comandos e respostas** vão direto para a fila SQS do destinatário.
- **Eventos** vão para o tópico SNS `matricula-eventos`, assinado pelas filas `turmas` e `financeiro`.
- Cada fila tem uma DLQ (`<fila>-dlq`). Depois de 3 recebimentos sem sucesso, a mensagem vai para lá.
- Todas as mensagens usam o mesmo envelope: `messageId`, `correlationId`, `type`, `version`, `occurredAt`, `payload`.
  Os contratos estão em [contracts/](contracts), em JSON Schema.
- O `correlationId` é sempre o id da matrícula. Por isso dá para seguir uma matrícula nos logs dos 3 serviços.

### Estados da matrícula

```mermaid
stateDiagram-v2
    [*] --> AGUARDANDO_VAGA: POST /matriculas
    AGUARDANDO_VAGA --> AGUARDANDO_PAGAMENTO: VagaReservada
    AGUARDANDO_VAGA --> CANCELADA: VagaRecusada
    AGUARDANDO_PAGAMENTO --> CONFIRMADA: CobrancaAprovada
    AGUARDANDO_PAGAMENTO --> CANCELADA: CobrancaRecusada ou prazo vencido
    CANCELADA --> CANCELADA: CobrancaAprovada atrasada → EstornarCobranca
```

## Detalhes de execução

O passo a passo para subir o ambiente está no início deste README. Nada da infraestrutura é criado
à mão: tudo vem do [docker-compose.yml](docker-compose.yml) e do [infra/init.sh](infra/init.sh).

Os 3 serviços e o front-end ficam no profile `servicos` do compose, ativado pelo arquivo [.env](.env)
(`COMPOSE_PROFILES=servicos`). Para subir só a infraestrutura, sem os serviços (para debugar):

```sh
docker compose up -d init db-matricula db-turmas db-financeiro
```

Usando a API diretamente (ou pelo arquivo [Matricula.http](servicos/matricula/Matricula.http)),
depois de criar uma turma:

```sh
curl -X POST localhost:8082/turmas -H "Content-Type: application/json" \
     -d '{"id":"SD-2026-2","nome":"Sistemas Distribuídos","vagas":10}'

curl -i -X POST localhost:8080/matriculas -H "Content-Type: application/json" \
     -d '{"alunoId":"aluno-1","turmaId":"SD-2026-2"}'
# HTTP/1.1 202 Accepted
# Location: /matriculas/mat-1ab89174

curl localhost:8080/matriculas/mat-1ab89174
```

O banco começa sem turmas: crie pela tela do front-end ou com `POST /turmas`.

| API | Serviço | Uso |
|---|---|---|
| `POST /matriculas` | Matrícula (8080) | Novo pedido de matrícula; responde 202 com o id |
| `GET /matriculas/{id}` | Matrícula (8080) | Estado de uma matrícula |
| `GET /matriculas?turmaId=` | Matrícula (8080) | As 200 matrículas mais recentes, opcionalmente de uma turma |
| `GET /turmas` | Turmas (8082) | Turmas com as vagas disponíveis |
| `POST /turmas` | Turmas (8082) | Cria uma turma: `{"id":"SD-2027-1","nome":"Sistemas Distribuídos","vagas":10}` |

### Front-end

O [frontend/](frontend) é uma página em HTML, CSS e JavaScript puros, sem build. Ela sobe junto com o
`docker compose up`, servida por um nginx em **http://localhost:3000**. Ela mostra as turmas com
as vagas, permite criar turmas e fazer matrículas, e lista as matrículas com a situação de cada uma,
atualizando a cada segundo. Os endereços das APIs ficam no topo do [app.js](frontend/app.js).
Também dá para abrir o `frontend/index.html` direto no navegador, por exemplo quando os serviços
estão rodando em debug.

Bancos acessíveis pelo host. Usuário e banco têm o nome do serviço, e a senha é `<serviço>-local`:

| Banco | Porta |
|---|---|
| db-matricula | 5441 |
| db-turmas | 5442 |
| db-financeiro | 5443 |

### Variáveis de ambiente

Endpoints, credenciais, filas e segredos vêm de variáveis de ambiente (veja o
[docker-compose.yml](docker-compose.yml)). Com `AWS_ENDPOINT_URL` vazio e credenciais
reais, o mesmo código roda na AWS.

| Variável | Serviço | Padrão | Uso |
|---|---|---|---|
| `AWS_ENDPOINT_URL` | todos | `http://ministack:4566` | Endpoint da AWS (MiniStack) |
| `SEGREDO_DB` | todos | `<serviço>/db` | Nome do segredo com as credenciais do banco |
| `FILA_ENTRADA` | todos | nome do serviço | Fila consumida |
| `PRAZO_PAGAMENTO_S` | Matrícula | `15` | Prazo para a cobrança ser aprovada |
| `VALOR_TAXA` | Matrícula | `150.00` | Valor da taxa de matrícula |
| `TOPICO_EVENTOS_ARN` | Matrícula | ARN de `matricula-eventos` | Tópico dos eventos |
| `GATEWAY_LATENCIA_MS` | Financeiro | `1000` | Latência do gateway simulado |
| `GATEWAY_TAXA_FALHA` | Financeiro | `0` | Probabilidade de falha do gateway (0 a 1) |
| `BUCKET_COMPROVANTES` | Financeiro | `matricula-comprovantes` | Bucket dos comprovantes |

### Rodando fora do Docker (debug)

Cada serviço tem uma configuração de debug pronta, que aponta para o MiniStack e os bancos
publicados no host (`localhost:4566` e `localhost:5441–5443`). Os serviços continuam lendo a
senha do Secrets Manager, pelo segredo `<serviço>/db-local`.

| Serviço | Arquivo | Porta |
|---|---|---|
| Matrícula | [Properties/launchSettings.json](servicos/matricula/Properties/launchSettings.json) | 8080 |
| Turmas | [.vscode/launch.json](servicos/turmas/.vscode/launch.json) | 8082 |
| Financeiro | [Properties/launchSettings.json](servicos/financeiro/Properties/launchSettings.json) | 8083 |

Para debugar, suba só a infraestrutura com `docker compose up -d init db-matricula db-turmas db-financeiro`
e inicie os serviços pelo Visual Studio / VS Code. Se os contêineres dos serviços estiverem rodando,
pare-os antes com `docker compose stop matricula turmas financeiro`: senão eles ocupam as portas e
disputam as mesmas filas com o debugger.

Os scripts de cenário de falha ficam em [demo/](demo) (`sh demo/f1-compensacao.sh` etc.), descritos
na seção "Cenários de falha". Eles criam turmas e matrículas de teste no banco.

## Requisitos → onde ver

| # | Requisito | Como foi feito | Onde |
|---|---|---|---|
| R1 | At-least-once com idempotência | Tabela `mensagens_processadas`: o `messageId` é gravado **na mesma transação** do efeito. Se já existe, a mensagem é ignorada. A mensagem só é apagada da fila depois do commit. | `Consumidor` de cada serviço; no Financeiro, [Cobranca.cs](servicos/financeiro/Cobranca.cs) e [Comprovantes.cs](servicos/financeiro/Comprovantes.cs) |
| R2 | Controle de concorrência | `UPDATE turmas SET vagas_disponiveis = vagas_disponiveis - 1 WHERE id = ? AND vagas_disponiveis > 0`: o Postgres trava a linha, e só quem consegue atualizar fica com a vaga. Há também um `CHECK (vagas_disponiveis >= 0)`. | [Vagas.java](servicos/turmas/src/main/java/turmas/Vagas.java) |
| R3 | API assíncrona | `POST /matriculas` responde 202 com o id; `GET /matriculas/{id}` devolve o estado | [Program.cs](servicos/matricula/Program.cs) |
| R4 | Consumidores concorrentes | O Financeiro roda **sempre com 2 réplicas** na mesma fila (`deploy.replicas: 2`). Nos cenários F5 e F8, Financeiro e Turmas sobem para 3 réplicas (`--scale financeiro=3` e `--scale turmas-replica=2`, que soma 2 cópias sem porta à principal na 8082). A outbox usa `FOR UPDATE SKIP LOCKED` para as réplicas não publicarem a mesma mensagem. | [docker-compose.yml](docker-compose.yml), `Outbox` de cada serviço |
| R5 | Dependência instável simulada | `GATEWAY_LATENCIA_MS` e `GATEWAY_TAXA_FALHA` | [Cobranca.cs](servicos/financeiro/Cobranca.cs) |
| R6 | Reconexão | Os loops de consumo e da outbox capturam o erro, esperam 2 s e tentam de novo. O serviço nunca cai por causa do broker. | `Consumidor` e `Outbox` de cada serviço |

Outras peças importantes:

- **Transactional outbox:** nenhum serviço publica direto no broker. A mensagem é gravada na tabela `outbox`
  junto com a mudança de estado, e um loop em segundo plano envia depois. Com o broker fora do ar, as mensagens
  esperam na outbox. Se o serviço cair entre enviar e marcar como enviada, a mensagem é reenviada com o mesmo
  `messageId`, e o inbox do destino descarta a cópia.
- **Saga orquestrada:** a Matrícula é a única que decide o andamento. Cada transição é um `UPDATE ... WHERE estado = X`.
  Quando duas coisas acontecem ao mesmo tempo (cobrança aprovada e prazo vencendo), só uma consegue atualizar a linha.
  Veja [Saga.cs](servicos/matricula/Saga.cs).
- **Gateway fora da transação:** o Financeiro chama o gateway antes de abrir a transação, porque uma chamada externa
  não tem rollback e não faz sentido segurar o banco durante a espera. Ele também lê **uma mensagem por vez**: com o
  gateway lento, um lote de 10 passaria do visibility timeout antes de terminar. Para ganhar vazão, sobe-se mais réplicas.

### Ordenação (R4)

A SQS padrão **não garante ordem**, e com várias réplicas a ordem de processamento também varia. O sistema não depende dela:

- Para uma mesma matrícula, só existe uma mensagem "em voo" por vez em cada etapa da saga. A Matrícula só manda
  `CobrarTaxa` depois de receber `VagaReservada`.
- A Matrícula reage olhando o **estado atual** do pedido, não a ordem de chegada. Uma `CobrancaAprovada` que
  chega com o pedido já cancelado não é um erro: vira estorno.
- No Turmas, confirmar ou liberar uma reserva só tem efeito se ela ainda estiver `RESERVADA`.
- Entre matrículas diferentes, a ordem não importa. Quem fica com a última vaga é quem o banco atender primeiro,
  e o `UPDATE` atômico garante que não há venda dupla.

Se a ordem fosse necessária, a alternativa seria a SQS FIFO com `MessageGroupId` = id da matrícula, ao custo de menor vazão.

## Cenários de falha

Cada cenário tem um script em [demo/](demo) que provoca a falha e mostra os logs e o estado dos bancos.
Cada script cria a própria turma, então eles rodam em qualquer ordem.

| # | Cenário | Script | Como provoca | Resultado esperado |
|---|---|---|---|---|
| F1 | Compensação | `sh demo/f1-compensacao.sh` | `GATEWAY_TAXA_FALHA=1` | Cobrança `RECUSADA`, matrícula `CANCELADA (COBRANCA_RECUSADA)`, vaga devolvida, comprovante de cancelamento no S3 |
| F2 | Serviço morre no meio | `sh demo/f2-servico-morre.sh` | `docker compose kill financeiro` durante a chamada ao gateway | A mensagem volta após o visibility timeout (60 s) e o Financeiro reiniciado processa: uma única cobrança |
| F3 | Mensagem duplicada | `sh demo/f3-duplicada.sh` | Mesmo `ReservarVaga` (mesmo `messageId`) 5 vezes | Uma reserva só (10 → 9 vagas); 4 "repetida, ignorada" no log |
| F4 | Mensagem venenosa | `sh demo/f4-venenosa.sh` | Payload inválido na fila `turmas` | 3 tentativas (a cada 30 s) e depois `turmas-dlq`; as outras matrículas seguem normalmente |
| F5 | Corrida pelo recurso | `sh demo/f5-corrida.sh` | 100 `POST` simultâneos para 10 vagas, com 3 réplicas do Turmas | Exatamente 10 `CONFIRMADA` e 90 `CANCELADA (SEM_VAGAS)`; 0 vagas sobrando |
| F6 | Broker fora do ar | `sh demo/f6-broker-fora.sh` | `docker compose stop ministack` por 30 s | A API continua aceitando (outbox acumula), os serviços tentam de novo, e ao voltar a outbox drena e tudo termina |
| F7 | Resposta tardia | `sh demo/f7-resposta-tardia.sh` | `GATEWAY_LATENCIA_MS=20000` (prazo de 15 s) | Matrícula `CANCELADA (PRAZO_EXPIRADO)` e vaga devolvida; a aprovação atrasada vira `ESTORNADA` |
| F8 | Escala horizontal | `sh demo/f8-escala.sh` | `--scale turmas-replica=2 --scale financeiro=3` (3 cópias de cada) | Reservas e cobranças divididas entre as réplicas, uma por matrícula |

## Decisões e justificativas

| Decisão | Por quê | Alternativa descartada |
|---|---|---|
| **SQS + SNS** como mensageria | Serviço gerenciado com DLQ e reentrega nativas. O SNS faz o fan-out dos eventos sem código extra, e quem publica não conhece os assinantes. | RabbitMQ: exigiria operar o broker, e as outras duas categorias teriam de ser gerenciadas. |
| **PostgreSQL**, um por serviço | Transação ACID para gravar o efeito, o inbox e a outbox juntos, e `UPDATE` atômico para as vagas. No CAP, reserva de vaga é caso CP: melhor recusar do que vender duas vezes. | DynamoDB: consistência eventual por padrão, e transações mais limitadas. |
| **Secrets Manager** | A senha do banco não fica no código nem na configuração do serviço; cada serviço só sabe o *nome* do segredo. | Senha em variável de ambiente: apareceria no compose e no `docker inspect`. |
| **S3** para os comprovantes | Comprovantes são documentos imutáveis, e cada um tem uma chave fixa (`comprovantes/{matricula}-{situacao}.txt`), então gravar duas vezes só sobrescreve o mesmo arquivo. | Guardar o texto no banco: mistura documento com dado transacional. |
| **Saga orquestrada** | Um único lugar decide o andamento e o prazo, o que evita a corrida entre "confirmar" e "expirar" e facilita explicar e depurar. | Coreografia: a lógica ficaria espalhada pelos serviços. |
| **MiniStack** | Emulador gratuito das APIs da AWS em um contêiner; o mesmo código roda na AWS trocando só o endpoint. | Nuvem pública: custo e conta, sem ganho para a avaliação. |

## Limitações conhecidas

- O MiniStack salva o estado **ao desligar**. `docker compose stop ministack` funciona (o compose espera até 40 s),
  mas um `docker kill` no MiniStack perde as filas. Para recuperar: `docker compose up -d init`; as outboxes então
  reenviam o que estava pendente.
- Se o Financeiro morrer **depois** de chamar o gateway e **antes** de gravar o resultado, o gateway é chamado de novo
  na reentrega. No banco fica uma única cobrança (o `matricula_id` é único). Num gateway real, isso se resolve
  enviando o id da matrícula como chave de idempotência, como faz o Stripe com o `Idempotency-Key`.
- Como o Financeiro processa uma mensagem por vez, enquanto ele espera um gateway lento os eventos na fila dele
  (por exemplo, o comprovante de uma matrícula cancelada) esperam também. Mais réplicas resolvem.
- Uma mensagem que falha 3 vezes por causa de um banco fora do ar (e não por ser inválida) também vai para a DLQ.
  Ela pode ser reenviada da DLQ para a fila original quando o banco voltar.
