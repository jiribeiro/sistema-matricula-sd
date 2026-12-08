#!/bin/sh
set -e

echo "Aguardando o MiniStack..."
until aws sqs list-queues >/dev/null 2>&1; do sleep 1; done

criar_fila() {
  nome=$1
  visibilidade=$2

  aws sqs create-queue --queue-name "$nome-dlq" >/dev/null
  dlq_url=$(aws sqs get-queue-url --queue-name "$nome-dlq" --query QueueUrl --output text)
  dlq_arn=$(aws sqs get-queue-attributes --queue-url "$dlq_url" \
    --attribute-names QueueArn --query Attributes.QueueArn --output text)

  cat > "/tmp/$nome.json" <<EOF
{
  "VisibilityTimeout": "$visibilidade",
  "RedrivePolicy": "{\"deadLetterTargetArn\":\"$dlq_arn\",\"maxReceiveCount\":\"3\"}"
}
EOF
  aws sqs create-queue --queue-name "$nome" --attributes "file:///tmp/$nome.json" >/dev/null
  echo "  fila $nome (visibility ${visibilidade}s) + $nome-dlq"
}

echo "Criando filas..."
criar_fila matricula 30
criar_fila turmas 30
criar_fila financeiro 60

echo "Criando tópico e assinaturas..."
topico_arn=$(aws sns create-topic --name matricula-eventos --query TopicArn --output text)

assinar() {
  fila=$1
  fila_url=$(aws sqs get-queue-url --queue-name "$fila" --query QueueUrl --output text)
  fila_arn=$(aws sqs get-queue-attributes --queue-url "$fila_url" \
    --attribute-names QueueArn --query Attributes.QueueArn --output text)

  existente=$(aws sns list-subscriptions-by-topic --topic-arn "$topico_arn" \
    --query "Subscriptions[?Endpoint=='$fila_arn'].SubscriptionArn" --output text)
  if [ -z "$existente" ] || [ "$existente" = "None" ]; then
    aws sns subscribe --topic-arn "$topico_arn" --protocol sqs \
      --notification-endpoint "$fila_arn" \
      --attributes RawMessageDelivery=true >/dev/null
  fi
  echo "  $fila assina matricula-eventos"
}

assinar turmas
assinar financeiro

echo "Criando bucket..."
aws s3api head-bucket --bucket matricula-comprovantes >/dev/null 2>&1 \
  || aws s3api create-bucket --bucket matricula-comprovantes >/dev/null
echo "  bucket matricula-comprovantes"

echo "Criando segredos..."
gravar_segredo() {
  nome=$1
  valor=$2
  if aws secretsmanager describe-secret --secret-id "$nome" >/dev/null 2>&1; then
    aws secretsmanager put-secret-value --secret-id "$nome" --secret-string "$valor" >/dev/null
  else
    aws secretsmanager create-secret --name "$nome" --secret-string "$valor" >/dev/null
  fi
}

criar_segredo() {
  servico=$1
  porta_local=$2
  credenciais="\"dbname\":\"$servico\",\"username\":\"$servico\",\"password\":\"$servico-local\""
  gravar_segredo "$servico/db"       "{\"host\":\"db-$servico\",\"port\":5432,$credenciais}"
  gravar_segredo "$servico/db-local" "{\"host\":\"localhost\",\"port\":$porta_local,$credenciais}"
  echo "  segredos $servico/db e $servico/db-local"
}

criar_segredo matricula   5441
criar_segredo turmas      5442
criar_segredo financeiro  5443

echo "Infraestrutura pronta. Tópico: $topico_arn"
