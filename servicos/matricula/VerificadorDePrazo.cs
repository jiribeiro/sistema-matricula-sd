sealed class VerificadorDePrazo(Banco banco, Saga saga) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var conn = await banco.AbrirAsync(ct);
                await using var tx = await conn.BeginTransactionAsync(ct);
                await saga.ExpirarPrazosAsync(conn, tx);
                await tx.CommitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                Log.Info($"verificador de prazo: erro ({e.Message})");
            }

            await Task.Delay(1000, ct);
        }
    }
}
