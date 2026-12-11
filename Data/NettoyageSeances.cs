using Microsoft.EntityFrameworkCore;
using StudyLink.Api;

namespace StudyLink.Data;

/// <summary>
/// Tâche de fond : supprime les créneaux dont la séance a eu lieu il y a plus de
/// <see cref="JoursConservation"/> jours (au démarrage du serveur, puis toutes les 6 heures).
/// </summary>
public class NettoyageSeances : BackgroundService
{
    public const int JoursConservation = 7;

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<NettoyageSeances> _log;

    public NettoyageSeances(IServiceScopeFactory scopes, ILogger<NettoyageSeances> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<StudyLinkContext>();
                var limite = DateOnly.FromDateTime(Clock.Now.AddDays(-JoursConservation));
                var n = await db.Slots.Where(s => s.Date < limite).ExecuteDeleteAsync(stop);
                if (n > 0) _log.LogInformation("Nettoyage : {Nombre} créneau(x) de plus de {Jours} jours supprimé(s).", n, JoursConservation);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                // Une erreur ponctuelle (base indisponible…) ne doit pas arrêter le serveur
                _log.LogWarning(e, "Nettoyage des anciennes séances impossible, nouvel essai plus tard.");
            }

            try { await Task.Delay(TimeSpan.FromHours(6), stop); }
            catch (OperationCanceledException) { break; }
        }
    }
}
