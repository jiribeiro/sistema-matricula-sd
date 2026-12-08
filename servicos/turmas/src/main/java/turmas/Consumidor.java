package turmas;

import com.fasterxml.jackson.databind.JsonNode;
import software.amazon.awssdk.services.sqs.SqsClient;
import software.amazon.awssdk.services.sqs.model.Message;

import java.sql.Connection;
import java.sql.PreparedStatement;

public class Consumidor {

    private final SqsClient sqs;
    private final Main.Banco banco;
    private final String fila;
    private final Vagas vagas;

    Consumidor(SqsClient sqs, Main.Banco banco, String fila, Vagas vagas) {
        this.sqs = sqs;
        this.banco = banco;
        this.fila = fila;
        this.vagas = vagas;
    }

    void consumirParaSempre() {
        String url = null;
        Main.log("consumindo a fila " + fila);

        while (true) {
            try {
                if (url == null) {
                    url = sqs.getQueueUrl(r -> r.queueName(fila)).queueUrl();
                }
                String urlFila = url;
                var resposta = sqs.receiveMessage(r -> r.queueUrl(urlFila)
                        .maxNumberOfMessages(10)
                        .waitTimeSeconds(20));

                for (Message m : resposta.messages()) {
                    processar(urlFila, m);
                }
            } catch (Exception e) {
                Main.log("erro ao ler a fila (" + e.getMessage() + "), tentando de novo em 2s");
                Main.dormir(2000);
            }
        }
    }

    private void processar(String urlFila, Message m) {
        try {
            JsonNode envelope = Main.JSON.readTree(m.body());
            String messageId = texto(envelope, "messageId");
            String tipo = texto(envelope, "type");
            JsonNode payload = envelope.get("payload");
            String matriculaId = texto(payload, "matriculaId");

            try (Connection c = banco.abrir()) {
                c.setAutoCommit(false);
                try {
                    if (!registrarNoInbox(c, messageId, tipo)) {
                        c.rollback();
                        Main.log(matriculaId + " " + tipo + " repetida (messageId " + messageId + "), ignorada");
                    } else {
                        switch (tipo) {
                            case "ReservarVaga" -> vagas.reservar(c, matriculaId, texto(payload, "turmaId"));
                            case "MatriculaConfirmada" -> vagas.confirmar(c, matriculaId);
                            case "MatriculaCancelada" -> vagas.liberar(c, matriculaId);
                            default -> throw new IllegalArgumentException("tipo desconhecido: " + tipo);
                        }
                        c.commit();
                    }
                } catch (Exception e) {
                    c.rollback();
                    throw e;
                }
            }

            sqs.deleteMessage(r -> r.queueUrl(urlFila).receiptHandle(m.receiptHandle()));

        } catch (Exception e) {
            Main.log("falha ao processar mensagem " + m.messageId() + ": " + e.getMessage()
                    + " (vai voltar para a fila)");
        }
    }

    private boolean registrarNoInbox(Connection c, String messageId, String tipo) throws Exception {
        try (PreparedStatement ps = c.prepareStatement(
                "INSERT INTO mensagens_processadas (message_id, tipo) VALUES (?, ?) ON CONFLICT DO NOTHING")) {
            ps.setString(1, messageId);
            ps.setString(2, tipo);
            return ps.executeUpdate() == 1;
        }
    }

    private static String texto(JsonNode no, String campo) {
        if (no == null || !no.hasNonNull(campo) || !no.get(campo).isTextual()) {
            throw new IllegalArgumentException("campo obrigatório ausente ou inválido: " + campo);
        }
        return no.get(campo).asText();
    }
}
