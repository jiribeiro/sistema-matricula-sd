const API_MATRICULA = "http://localhost:8080";
const API_TURMAS = "http://localhost:8082";

const MOTIVOS = {
  SEM_VAGAS: "Turma sem vagas",
  TURMA_INEXISTENTE: "Turma não existe",
  COBRANCA_RECUSADA: "Pagamento recusado",
  PRAZO_EXPIRADO: "Pagamento não confirmado no prazo",
};

const $ = (id) => document.getElementById(id);

function seguro(texto) {
  const div = document.createElement("div");
  div.textContent = texto ?? "";
  return div.innerHTML;
}

function marcarStatus(elemento, online) {
  elemento.classList.toggle("online", online);
  elemento.classList.toggle("offline", !online);
}

function mostrarMensagem(elemento, texto, tipo) {
  elemento.textContent = texto;
  elemento.className = "mensagem " + (tipo || "");
}

let turmas = [];

async function carregarTurmas() {
  try {
    const resposta = await fetch(`${API_TURMAS}/turmas`);
    turmas = await resposta.json();
    marcarStatus($("status-turmas"), true);
  } catch {
    marcarStatus($("status-turmas"), false);
    return;
  }

  $("lista-turmas").innerHTML = turmas.length === 0
    ? `<tr><td colspan="2" class="vazio">Nenhuma turma</td></tr>`
    : turmas.map((t) => {
        const ocupacao = t.vagasTotais === 0 ? 0 : (t.vagasDisponiveis / t.vagasTotais) * 100;
        return `<tr>
          <td>${seguro(t.nome)}<span class="codigo">${seguro(t.id)}</span></td>
          <td>${t.vagasDisponiveis} de ${t.vagasTotais}
            <div class="barra ${t.vagasDisponiveis === 0 ? "esgotada" : ""}"><div style="width:${ocupacao}%"></div></div>
          </td>
        </tr>`;
      }).join("");

  const chave = turmas.map((t) => `${t.id}|${t.nome}`).join(";");
  if (chave !== chaveTurmas) {
    chaveTurmas = chave;
    atualizarSelect($("turma-escolhida"), "Escolha a turma", false);
    atualizarSelect($("filtro-turma"), "Todas as turmas", true);
  }
}

let chaveTurmas = "";

function atualizarSelect(select, textoVazio, vazioEscolhivel) {
  const escolhida = select.value;
  const primeira = `<option value="" ${vazioEscolhivel ? "" : "disabled"}>${textoVazio}</option>`;
  select.innerHTML = primeira + turmas
    .map((t) => `<option value="${seguro(t.id)}">${seguro(t.nome)} (${seguro(t.id)})</option>`)
    .join("");
  select.value = turmas.some((t) => t.id === escolhida) ? escolhida : "";
}

$("form-turma").addEventListener("submit", async (evento) => {
  evento.preventDefault();
  const corpo = {
    id: $("turma-id").value.trim(),
    nome: $("turma-nome").value.trim(),
    vagas: Number($("turma-vagas").value),
  };
  try {
    const resposta = await fetch(`${API_TURMAS}/turmas`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(corpo),
    });
    const dados = await resposta.json();
    if (resposta.ok) {
      mostrarMensagem($("msg-turma"), `Turma ${dados.id} criada com ${dados.vagasTotais} vagas.`, "ok");
      $("form-turma").reset();
      carregarTurmas();
    } else {
      mostrarMensagem($("msg-turma"), dados.erro, "erro");
    }
  } catch {
    mostrarMensagem($("msg-turma"), "Serviço Turmas fora do ar.", "erro");
  }
});

async function carregarMatriculas() {
  const filtro = $("filtro-turma").value;
  const url = `${API_MATRICULA}/matriculas` + (filtro ? `?turmaId=${encodeURIComponent(filtro)}` : "");

  let matriculas;
  try {
    const resposta = await fetch(url);
    matriculas = await resposta.json();
    marcarStatus($("status-matricula"), true);
  } catch {
    marcarStatus($("status-matricula"), false);
    return;
  }

  const contar = (prefixo) => matriculas.filter((m) => m.estado.startsWith(prefixo)).length;
  $("qtd-aguardando").textContent = contar("AGUARDANDO");
  $("qtd-confirmada").textContent = contar("CONFIRMADA");
  $("qtd-cancelada").textContent = contar("CANCELADA");

  $("lista-matriculas").innerHTML = matriculas.length === 0
    ? `<tr><td colspan="6" class="vazio">Nenhuma matrícula</td></tr>`
    : matriculas.map((m, i) => `<tr>
        <td class="numero-linha">${i + 1}</td>
        <td>${seguro(m.id)}</td>
        <td>${seguro(m.alunoId)}</td>
        <td>${seguro(m.turmaId)}</td>
        <td>${selo(m)}</td>
        <td>${new Date(m.atualizadaEm).toLocaleString("pt-BR")}</td>
      </tr>`).join("");
}

function selo(m) {
  if (m.estado === "CONFIRMADA") return `<span class="selo confirmada">Confirmada</span>`;
  if (m.estado === "CANCELADA") {
    const motivo = MOTIVOS[m.motivoCancelamento] || m.motivoCancelamento;
    return `<span class="selo cancelada">Cancelada</span><span class="motivo">${seguro(motivo)}</span>`;
  }
  const texto = m.estado === "AGUARDANDO_VAGA" ? "Aguardando vaga" : "Aguardando pagamento";
  return `<span class="selo aguardando">${texto}</span>`;
}

$("form-matricula").addEventListener("submit", async (evento) => {
  evento.preventDefault();
  const corpo = { alunoId: $("aluno-id").value.trim(), turmaId: $("turma-escolhida").value };
  try {
    const resposta = await fetch(`${API_MATRICULA}/matriculas`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(corpo),
    });
    const dados = await resposta.json();
    if (resposta.status === 202) {
      mostrarMensagem($("msg-matricula"), `Pedido aceito: ${dados.id}. Acompanhe na lista ao lado.`, "ok");
      $("aluno-id").value = "";
      carregarMatriculas();
    } else {
      mostrarMensagem($("msg-matricula"), dados.erro || `Erro ${resposta.status}`, "erro");
    }
  } catch {
    mostrarMensagem($("msg-matricula"), "Serviço Matrícula fora do ar.", "erro");
  }
});

$("filtro-turma").addEventListener("change", carregarMatriculas);

async function atualizar() {
  await Promise.all([carregarTurmas(), carregarMatriculas()]);
  setTimeout(atualizar, 1000);
}

atualizar();
