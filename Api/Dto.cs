using System.Globalization;
using StudyLink.Models;

namespace StudyLink.Api;

/// <summary>
/// Conversion des entités en objets JSON pour le front (même forme que l'ancien js/store.js).
/// On n'envoie jamais le hash du mot de passe, ni l'email des autres étudiants.
/// </summary>
public static class Dto
{
    public static string Iso(DateTime d) =>
        DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string IsoDate(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Hm(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static object User(User u, bool withEmail) => new
    {
        id = u.Id,
        prenom = u.Prenom,
        nom = u.Nom,
        email = withEmail ? u.Email : null,
        annee = u.Annee,
        genre = u.Genre,
        bio = u.Bio,
        aide = u.Subjects.Where(s => s.Kind == "aide").Select(s => s.Matiere).ToList(),
        besoin = u.Subjects.Where(s => s.Kind == "besoin").Select(s => s.Matiere).ToList(),
        createdAt = Iso(u.CreatedAt)
    };

    public static object Slot(Slot s) => new
    {
        id = s.Id,
        type = s.Type,
        auteurId = s.AuteurId,
        matiere = s.Matiere,
        annee = s.Annee,
        date = IsoDate(s.Date),
        debut = Hm(s.Debut),
        fin = Hm(s.Fin),
        lieu = s.Lieu,
        details = s.Details,
        reservedBy = s.ReservedById,
        statut = s.Statut,
        createdAt = Iso(s.CreatedAt),
        rating = s.Rating,
        feedback = s.Feedback
    };

    public static object Conversation(Conversation c) => new
    {
        id = c.Id,
        participants = c.Participants.Select(p => p.UserId).ToList(),
        lastRead = c.Participants.Where(p => p.LastReadAt != null)
            .ToDictionary(p => p.UserId.ToString(CultureInfo.InvariantCulture), p => Iso(p.LastReadAt!.Value)),
        messages = c.Messages.OrderBy(m => m.At).ThenBy(m => m.Id).Select(m => new
        {
            id = m.Id,
            from = m.FromUserId.HasValue ? m.FromUserId.Value.ToString(CultureInfo.InvariantCulture) : "system",
            text = m.Text,
            at = Iso(m.At)
        }).ToList()
    };

    public static object Notification(Notification n) => new
    {
        id = n.Id,
        userId = n.UserId,
        text = n.Text,
        link = n.Link,
        at = Iso(n.At),
        read = n.Read
    };
}

// ----- Corps des requêtes envoyées par le front -----
public record LoginRequest(string? Email, string? Password);
public record RegisterRequest(string? Prenom, string? Nom, string? Email, string? Password, string? Annee);
public record ProfileRequest(string? Prenom, string? Nom, string? Annee, string? Genre, string? Bio, List<string>? Aide, List<string>? Besoin);
public record PasswordRequest(string? OldPassword, string? NewPassword);
public record DeleteAccountRequest(string? Password);
public record ResetRequest(string? Key);
public record SlotRequest(string? Type, string? Matiere, string? Annee, string? Date, string? Debut, string? Fin, string? Lieu, string? Details);
public record CompleteRequest(int? Rating, string? Feedback);
public record NewConversationRequest(int OtherUserId);
public record MessageRequest(string? Text);
