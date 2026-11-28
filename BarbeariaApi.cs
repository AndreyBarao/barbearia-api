#:sdk Microsoft.NET.Sdk.Web
#:property TargetFramework=net10.0
#:property PublishAot=false
#nullable enable

using System.Collections.Concurrent;

// API de barbearia — ASP.NET Core em arquivo único.
// Execute com o SDK .NET 10: dotnet run --file BarbeariaApi.cs -- --urls http://localhost:5080
// Fluxo: POST /barbeiros → POST /barbearias → POST /clientes → POST /agendamentos.
// Conclusão: POST /agendamentos/{id}/concluir. Avaliação: POST /agendamentos/{id}/avaliacao.
// Para percorrer o arquivo no editor, recolha ou expanda as regiões abaixo.

#region Inicialização da API
// Registra os serviços, conecta as interfaces aos repositórios e publica as rotas.

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddSingleton<IEstabelecimentos, CatalogoMemoria>();
builder.Services.AddSingleton<IClientes, ClientesMemoria>();
builder.Services.AddSingleton<IAgenda, AgendaMemoria>();
builder.Services.AddScoped<Catalogo>();
builder.Services.AddScoped<ICatalogoAgenda>(p => p.GetRequiredService<Catalogo>());
builder.Services.AddScoped<CadastroClientes>();
builder.Services.AddScoped<IConsultaClientes>(p => p.GetRequiredService<CadastroClientes>());
builder.Services.AddScoped<AgendaServico>();

var app = builder.Build();
app.UseErrosHttp();
app.MapCatalogo();
app.MapClientes();
app.MapAgenda();
app.Run();

#endregion

#region Rotas HTTP
// Os endpoints recebem o JSON, chamam o caso de uso e montam a resposta HTTP.

public static class ClientesEndpoints
{
    public static void MapClientes(this WebApplication app)
    {
        var grupo = app.MapGroup("/clientes");
        grupo.MapPost("", (ClienteEntrada entrada, CadastroClientes cadastro) =>
        {
            var cliente = cadastro.Cadastrar(entrada.Nome, entrada.Telefone);
            return Results.Created($"/clientes/{cliente.Id}", ClienteSaida.De(cliente));
        });
        grupo.MapGet("/{id:guid}", (Guid id, CadastroClientes cadastro) => ClienteSaida.De(cadastro.Buscar(id)));
    }
}

public static class CatalogoEndpoints
{
    public static void MapCatalogo(this WebApplication app)
    {
        var profissionais = app.MapGroup("/barbeiros");
        profissionais.MapPost("", (BarbeiroEntrada entrada, Catalogo catalogo) =>
        {
            var b = catalogo.Cadastrar(new Barbeiro(entrada.Nome, entrada.Telefone, entrada.Especialidades));
            return Results.Created($"/barbeiros/{b.Id}", BarbeiroSaida.De(b));
        });
        profissionais.MapGet("/{id:guid}", (Guid id, Catalogo c) => BarbeiroSaida.De(c.BarbeiroPorId(id)));

        var lojas = app.MapGroup("/barbearias");
        lojas.MapPost("", (BarbeariaEntrada entrada, Catalogo catalogo) =>
        {
            var e = entrada.Endereco ?? throw new EntradaInvalida("Informe o endereço.");
            var servicos = Campo.Lista(entrada.Servicos, "servicos").Select(s =>
                new Servico(s.Nome, s.DuracaoMinutos, s.PrecoTabela ?? throw new EntradaInvalida("Informe o preço.")));
            var loja = catalogo.Cadastrar(new Barbearia(entrada.Nome, entrada.Telefone,
                new Endereco(e.Rua, e.Numero, e.Cidade), entrada.BarbeiroIds ?? [], servicos));
            return Results.Created($"/barbearias/{loja.Id}", BarbeariaSaida.De(loja));
        });
        lojas.MapGet("/{id:guid}", (Guid id, Catalogo c) => BarbeariaSaida.De(c.BarbeariaPorId(id)));
    }
}

public static class AgendaEndpoints
{
    public static void MapAgenda(this WebApplication app)
    {
        var grupo = app.MapGroup("/agendamentos");
        grupo.MapPost("", (AgendarEntrada e, AgendaServico agenda) =>
        {
            var a = agenda.Agendar(e.ClienteId, e.BarbeiroId, e.DataHora, e.ServicoIds);
            return Results.Created($"/agendamentos/{a.Id}", AgendamentoSaida.De(a));
        });
        grupo.MapGet("/{id:guid}", (Guid id, AgendaServico s) => AgendamentoSaida.De(s.Buscar(id)));
        grupo.MapPost("/{id:guid}/concluir", (Guid id, AgendaServico s) => AgendamentoSaida.De(s.Concluir(id)));
        grupo.MapPost("/{id:guid}/cancelar", (Guid id, AgendaServico s) => AgendamentoSaida.De(s.Cancelar(id)));
        grupo.MapPost("/{id:guid}/avaliacao", (Guid id, AvaliarEntrada e, AgendaServico s) =>
            AgendamentoSaida.De(s.Avaliar(id, e.Nota, e.Comentario)));
    }
}

#endregion

#region Contratos de entrada e saída
// Entrada descreve os campos aceitos. Saída define os campos devolvidos ao consumidor.

public sealed record ClienteEntrada(string Nome, string Telefone);

public sealed record ClienteSaida(Guid Id, string Nome, string Telefone)
{
    public static ClienteSaida De(Cliente c) => new(c.Id, c.Nome, c.Telefone);
}

public sealed record BarbeiroEntrada(string Nome, string Telefone, string[]? Especialidades);

public sealed record BarbeiroSaida(Guid Id, string Nome, string Telefone, IReadOnlyList<string> Especialidades)
{
    public static BarbeiroSaida De(Barbeiro b) => new(b.Id, b.Nome, b.Telefone, b.Especialidades);
}

public sealed record EnderecoDados(string Rua, string Numero, string Cidade);

public sealed record ServicoEntrada(string Nome, int DuracaoMinutos, decimal? PrecoTabela);

public sealed record ServicoSaida(Guid Id, string Nome, int DuracaoMinutos, decimal PrecoTabela);

public sealed record BarbeariaEntrada(string Nome, string Telefone, EnderecoDados? Endereco,
    Guid[]? BarbeiroIds, ServicoEntrada[]? Servicos);

public sealed record BarbeariaSaida(Guid Id, string Nome, string Telefone, EnderecoDados Endereco,
    IReadOnlyList<Guid> BarbeiroIds, IEnumerable<ServicoSaida> Servicos)
{
    public static BarbeariaSaida De(Barbearia b) => new(b.Id, b.Nome, b.Telefone,
        new(b.Endereco.Rua, b.Endereco.Numero, b.Endereco.Cidade), b.BarbeiroIds,
        b.Servicos.Select(s => new ServicoSaida(s.Id, s.Nome, s.DuracaoMinutos, s.PrecoTabela)));
}

public sealed record AgendarEntrada(Guid ClienteId, Guid BarbeiroId, DateTimeOffset DataHora, Guid[]? ServicoIds);

public sealed record AvaliarEntrada(int Nota, string? Comentario);

public sealed record ItemSaida(Guid ServicoId, decimal PrecoCobrado);

public sealed record AvaliacaoSaida(int Nota, string? Comentario);

public sealed record AgendamentoSaida(Guid Id, Guid ClienteId, Guid BarbeiroId, DateTimeOffset DataHora,
    string Status, IEnumerable<ItemSaida> Itens, AvaliacaoSaida? Avaliacao)
{
    public static AgendamentoSaida De(Agendamento a) => new(a.Id, a.ClienteId, a.BarbeiroId,
        a.DataHora, a.Status.ToString(), a.Itens.Select(i => new ItemSaida(i.ServicoId, i.PrecoCobrado)),
        a.Avaliacao is { } v ? new AvaliacaoSaida(v.Nota, v.Comentario) : null);
}

#endregion

#region Casos de uso
// O catálogo fornece os preços. A agenda copia o valor de cada serviço para o respectivo item da reserva.

public sealed class CadastroClientes(IClientes dados) : IConsultaClientes
{
    public Cliente Cadastrar(string nome, string telefone)
    {
        var cliente = new Cliente(nome, telefone);
        dados.Adicionar(cliente);
        return cliente;
    }

    public Cliente Buscar(Guid id) => dados.Buscar(id) ?? throw new Ausente("Cliente não encontrado.");
    public void ExigirExistente(Guid id) => Buscar(id);
}

public sealed class Catalogo(IEstabelecimentos dados) : ICatalogoAgenda
{
    public Barbeiro Cadastrar(Barbeiro barbeiro)
    {
        dados.Salvar(barbeiro);
        return barbeiro;
    }

    public Barbearia Cadastrar(Barbearia barbearia)
    {
        dados.RegistrarComEquipe(barbearia);
        return barbearia;
    }

    public Barbeiro BarbeiroPorId(Guid id) =>
        dados.BuscarBarbeiro(id) ?? throw new Ausente("Barbeiro não encontrado.");

    public Barbearia BarbeariaPorId(Guid id) =>
        dados.BuscarBarbearia(id) ?? throw new Ausente("Barbearia não encontrada.");

    public IReadOnlyList<PrecoServico> ConsultarPrecos(Guid barbeiroId, IReadOnlyList<Guid> servicoIds)
    {
        BarbeiroPorId(barbeiroId);
        var loja = dados.BuscarPorBarbeiro(barbeiroId)
            ?? throw new Conflito("O barbeiro ainda não está vinculado a uma barbearia.");
        return servicoIds.Select(id =>
        {
            var servico = loja.Servicos.FirstOrDefault(s => s.Id == id)
                ?? throw new EntradaInvalida("Serviço fora do catálogo desta barbearia.");
            return new PrecoServico(id, servico.PrecoTabela);
        }).ToArray();
    }
}

public sealed class AgendaServico(IAgenda agenda, IConsultaClientes clientes, ICatalogoAgenda catalogo)
{
    public Agendamento Agendar(Guid clienteId, Guid barbeiroId, DateTimeOffset dataHora,
        IEnumerable<Guid>? servicoIds)
    {
        var ids = Campo.Lista(servicoIds, "servicoIds");
        clientes.ExigirExistente(clienteId);
        var itens = catalogo.ConsultarPrecos(barbeiroId, ids)
            .Select(s => new ItemAgendamento(s.ServicoId, s.Preco));
        var novo = new Agendamento(clienteId, barbeiroId, dataHora, itens);
        agenda.Adicionar(novo);
        return novo;
    }

    public Agendamento Buscar(Guid id) => agenda.Buscar(id) ?? throw new Ausente("Agendamento não encontrado.");
    public Agendamento Concluir(Guid id) => agenda.Alterar(id, a => a.Concluir());
    public Agendamento Cancelar(Guid id) => agenda.Alterar(id, a => a.Cancelar());
    public Agendamento Avaliar(Guid id, int nota, string? comentario) =>
        agenda.Alterar(id, a => a.Avaliar(nota, comentario));
}

#endregion

#region Domínio e validações
// As entidades protegem as relações do diagrama e as transições de estado do atendimento.

public sealed class Endereco(string rua, string numero, string cidade)
{
    public string Rua { get; } = Campo.Texto(rua, "a rua");
    public string Numero { get; } = Campo.Texto(numero, "o número");
    public string Cidade { get; } = Campo.Texto(cidade, "a cidade");
}

public sealed class Cliente(string nome, string telefone)
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Nome { get; } = Campo.Texto(nome, "o nome");
    public string Telefone { get; } = Campo.Texto(telefone, "o telefone");
}

public sealed class Barbeiro(string nome, string telefone, IEnumerable<string>? especialidades)
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Nome { get; } = Campo.Texto(nome, "o nome");
    public string Telefone { get; } = Campo.Texto(telefone, "o telefone");
    public IReadOnlyList<string> Especialidades { get; } = Array.AsReadOnly(
        (especialidades ?? []).Select(e => Campo.Texto(e, "a especialidade")).ToArray());
}

public sealed class Servico(string nome, int duracaoMinutos, decimal precoTabela)
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Nome { get; } = Campo.Texto(nome, "o nome do serviço");
    public int DuracaoMinutos { get; } = duracaoMinutos > 0 ? duracaoMinutos
        : throw new EntradaInvalida("A duração deve ser positiva.");
    public decimal PrecoTabela { get; } = precoTabela >= 0 ? precoTabela
        : throw new EntradaInvalida("O preço deve ser maior ou igual a zero.");
}

public sealed class Barbearia(string nome, string telefone, Endereco endereco,
    IEnumerable<Guid> barbeiros, IEnumerable<Servico> servicos)
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Nome { get; } = Campo.Texto(nome, "o nome da barbearia");
    public string Telefone { get; } = Campo.Texto(telefone, "o telefone da barbearia");
    public Endereco Endereco { get; } = endereco ?? throw new EntradaInvalida("Informe o endereço.");
    public IReadOnlyList<Guid> BarbeiroIds { get; } = Campo.Lista(barbeiros.Distinct(), "barbeiroIds");
    public IReadOnlyList<Servico> Servicos { get; } = Campo.Lista(servicos, "servicos");
}

public enum StatusAgendamento { Confirmado, Cancelado, Concluido }

public sealed record ItemAgendamento(Guid ServicoId, decimal PrecoCobrado);

public sealed class Avaliacao(int nota, string? comentario)
{
    public int Nota { get; } = nota is >= 1 and <= 5 ? nota
        : throw new EntradaInvalida("A nota deve estar entre 1 e 5.");
    public string? Comentario { get; } = comentario?.Trim();
}

public sealed record Agendamento
{
    public Guid Id { get; } = Guid.NewGuid();
    public Guid ClienteId { get; }
    public Guid BarbeiroId { get; }
    public DateTimeOffset DataHora { get; }
    public IReadOnlyList<ItemAgendamento> Itens { get; }
    public StatusAgendamento Status { get; private init; } = StatusAgendamento.Confirmado;
    public Avaliacao? Avaliacao { get; private init; }

    public Agendamento(Guid clienteId, Guid barbeiroId, DateTimeOffset dataHora,
        IEnumerable<ItemAgendamento> itens)
    {
        ClienteId = clienteId;
        BarbeiroId = barbeiroId;
        DataHora = dataHora != default ? dataHora : throw new EntradaInvalida("Informe dataHora.");
        Itens = Campo.Lista(itens, "itens");
    }

    public Agendamento Concluir()
    {
        ExigirConfirmado();
        return this with { Status = StatusAgendamento.Concluido };
    }

    public Agendamento Cancelar()
    {
        ExigirConfirmado();
        return this with { Status = StatusAgendamento.Cancelado };
    }

    public Agendamento Avaliar(int nota, string? comentario)
    {
        if (Status != StatusAgendamento.Concluido)
            throw new Conflito("Somente atendimentos concluídos podem receber avaliação.");
        if (Avaliacao is not null)
            throw new Conflito("O agendamento já foi avaliado.");
        return this with { Avaliacao = new Avaliacao(nota, comentario) };
    }

    private void ExigirConfirmado()
    {
        if (Status != StatusAgendamento.Confirmado)
            throw new Conflito("Esta operação exige um agendamento confirmado.");
    }
}

public static class Campo
{
    public static string Texto(string? valor, string nome) =>
        !string.IsNullOrWhiteSpace(valor) ? valor.Trim()
            : throw new EntradaInvalida($"Informe {nome}.");

    public static IReadOnlyList<T> Lista<T>(IEnumerable<T>? valores, string nome)
    {
        var copia = valores?.ToArray();
        if (copia is not { Length: > 0 } || copia.Any(v => v is null))
            throw new EntradaInvalida($"Informe pelo menos um elemento válido em {nome}.");
        return Array.AsReadOnly(copia);
    }
}

#endregion

#region Interfaces de consulta e persistência
// Os serviços usam estes contratos. Cada repositório implementa as operações necessárias ao seu cadastro.

public interface IConsultaClientes
{
    void ExigirExistente(Guid id);
}

public sealed record PrecoServico(Guid ServicoId, decimal Preco);

public interface ICatalogoAgenda
{
    IReadOnlyList<PrecoServico> ConsultarPrecos(Guid barbeiroId, IReadOnlyList<Guid> servicoIds);
}

public interface IClientes
{
    void Adicionar(Cliente cliente);
    Cliente? Buscar(Guid id);
}

public interface IEstabelecimentos
{
    void Salvar(Barbeiro barbeiro);
    Barbeiro? BuscarBarbeiro(Guid id);
    // Operação atômica: verificar existência e exclusividade da equipe e inserir a barbearia.
    void RegistrarComEquipe(Barbearia barbearia);
    Barbearia? BuscarBarbearia(Guid id);
    Barbearia? BuscarPorBarbeiro(Guid id);
}

public interface IAgenda
{
    void Adicionar(Agendamento novo);
    Agendamento? Buscar(Guid id);
    // Aplica a transição ao estado mais recente. Em caso de exceção, preserva o anterior.
    Agendamento Alterar(Guid id, Func<Agendamento, Agendamento> transicao);
}

#endregion

#region Persistência em memória
// Os dados duram enquanto o servidor estiver em execução. As alterações de equipe e avaliação são atômicas.

public sealed class ClientesMemoria : IClientes
{
    private readonly ConcurrentDictionary<Guid, Cliente> clientes = new();

    public void Adicionar(Cliente cliente) => clientes[cliente.Id] = cliente;
    public Cliente? Buscar(Guid id) => clientes.GetValueOrDefault(id);
}

public sealed class CatalogoMemoria : IEstabelecimentos
{
    private readonly object trava = new();
    private readonly Dictionary<Guid, Barbeiro> profissionais = new();
    private readonly Dictionary<Guid, Barbearia> lojas = new();
    private readonly Dictionary<Guid, Barbearia> vinculos = new();

    public void Salvar(Barbeiro barbeiro)
    {
        lock (trava) profissionais.Add(barbeiro.Id, barbeiro);
    }

    public void RegistrarComEquipe(Barbearia barbearia)
    {
        lock (trava)
        {
            if (barbearia.BarbeiroIds.Any(id => !profissionais.ContainsKey(id)))
                throw new Ausente("Um dos barbeiros informados não existe.");
            if (barbearia.BarbeiroIds.Any(vinculos.ContainsKey))
                throw new Conflito("Um dos barbeiros já possui vínculo com outra barbearia.");
            lojas.Add(barbearia.Id, barbearia);
            foreach (var id in barbearia.BarbeiroIds) vinculos.Add(id, barbearia);
        }
    }

    public Barbeiro? BuscarBarbeiro(Guid id) { lock (trava) return profissionais.GetValueOrDefault(id); }
    public Barbearia? BuscarBarbearia(Guid id) { lock (trava) return lojas.GetValueOrDefault(id); }
    public Barbearia? BuscarPorBarbeiro(Guid id) { lock (trava) return vinculos.GetValueOrDefault(id); }
}

public sealed class AgendaMemoria : IAgenda
{
    private readonly object trava = new();
    private readonly Dictionary<Guid, Agendamento> registros = new();

    public void Adicionar(Agendamento novo)
    {
        lock (trava) registros.Add(novo.Id, novo);
    }

    public Agendamento? Buscar(Guid id)
    {
        lock (trava) return registros.GetValueOrDefault(id);
    }

    public Agendamento Alterar(Guid id, Func<Agendamento, Agendamento> transicao)
    {
        lock (trava)
        {
            var atual = registros.GetValueOrDefault(id) ?? throw new Ausente("Agendamento não encontrado.");
            var novo = transicao(atual);
            registros[id] = novo;
            return novo;
        }
    }
}

#endregion

#region Tratamento de erros
// O domínio e a aplicação sinalizam erros por exceções. O middleware escolhe o status HTTP correspondente.

public sealed class EntradaInvalida(string mensagem) : Exception(mensagem) { }

public sealed class Ausente(string mensagem) : Exception(mensagem) { }

public sealed class Conflito(string mensagem) : Exception(mensagem) { }

public static class ErrosHttp
{
    public static void UseErrosHttp(this WebApplication app)
    {
        app.Use(async (contexto, proximo) =>
        {
            try { await proximo(contexto); }
            catch (Exception ex) when (ex is EntradaInvalida or Ausente or Conflito or BadHttpRequestException)
            {
                contexto.Response.StatusCode = ex switch
                {
                    Ausente => 404,
                    Conflito => 409,
                    BadHttpRequestException erro => erro.StatusCode,
                    _ => 400
                };
                var mensagem = ex is BadHttpRequestException ? "Verifique o formato da requisição." : ex.Message;
                await contexto.Response.WriteAsJsonAsync(new { mensagem });
            }
        });
    }
}

#endregion
