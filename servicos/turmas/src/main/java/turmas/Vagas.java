package turmas;

import com.fasterxml.jackson.databind.node.ObjectNode;

import java.sql.Connection;
import java.sql.PreparedStatement;
import java.sql.ResultSet;
import java.sql.SQLException;

public class Vagas {

    private final String filaMatricula;

    Vagas(String filaMatricula) {
        this.filaMatricula = filaMatricula;
    }

    void reservar(Connection c, String matriculaId, String turmaId) throws SQLException {
        Integer restantes = null;
        try (PreparedStatement ps = c.prepareStatement(
                "UPDATE turmas SET vagas_disponiveis = vagas_disponiveis - 1 "
                        + "WHERE id = ? AND vagas_disponiveis > 0 RETURNING vagas_disponiveis")) {
            ps.setString(1, turmaId);
            try (ResultSet rs = ps.executeQuery()) {
                if (rs.next()) {
                    restantes = rs.getInt(1);
                }
            }
        }

        ObjectNode payload = Main.JSON.createObjectNode()
                .put("matriculaId", matriculaId)
                .put("turmaId", turmaId);

        if (restantes != null) {
            try (PreparedStatement ps = c.prepareStatement(
                    "INSERT INTO reservas (matricula_id, turma_id, estado) VALUES (?, ?, 'RESERVADA')")) {
                ps.setString(1, matriculaId);
                ps.setString(2, turmaId);
                ps.executeUpdate();
            }
            Outbox.gravar(c, filaMatricula, "VagaReservada", matriculaId, payload);
            Main.log(matriculaId + " vaga RESERVADA em " + turmaId + " (restam " + restantes + ")");
        } else {
            String motivo = turmaExiste(c, turmaId) ? "SEM_VAGAS" : "TURMA_INEXISTENTE";
            payload.put("motivo", motivo);
            Outbox.gravar(c, filaMatricula, "VagaRecusada", matriculaId, payload);
            Main.log(matriculaId + " vaga RECUSADA em " + turmaId + " (" + motivo + ")");
        }
    }

    void confirmar(Connection c, String matriculaId) throws SQLException {
        try (PreparedStatement ps = c.prepareStatement(
                "UPDATE reservas SET estado = 'CONFIRMADA', atualizada_em = now() "
                        + "WHERE matricula_id = ? AND estado = 'RESERVADA'")) {
            ps.setString(1, matriculaId);
            int linhas = ps.executeUpdate();
            Main.log(matriculaId + (linhas == 1 ? " reserva CONFIRMADA" : " nada a confirmar"));
        }
    }

    void liberar(Connection c, String matriculaId) throws SQLException {
        String turmaId = null;
        try (PreparedStatement ps = c.prepareStatement(
                "UPDATE reservas SET estado = 'LIBERADA', atualizada_em = now() "
                        + "WHERE matricula_id = ? AND estado = 'RESERVADA' RETURNING turma_id")) {
            ps.setString(1, matriculaId);
            try (ResultSet rs = ps.executeQuery()) {
                if (rs.next()) {
                    turmaId = rs.getString(1);
                }
            }
        }

        if (turmaId == null) {
            Main.log(matriculaId + " nada a liberar");
            return;
        }

        try (PreparedStatement ps = c.prepareStatement(
                "UPDATE turmas SET vagas_disponiveis = vagas_disponiveis + 1 WHERE id = ?")) {
            ps.setString(1, turmaId);
            ps.executeUpdate();
        }
        Main.log(matriculaId + " vaga LIBERADA em " + turmaId);
    }

    private boolean turmaExiste(Connection c, String turmaId) throws SQLException {
        try (PreparedStatement ps = c.prepareStatement("SELECT 1 FROM turmas WHERE id = ?")) {
            ps.setString(1, turmaId);
            try (ResultSet rs = ps.executeQuery()) {
                return rs.next();
            }
        }
    }
}
