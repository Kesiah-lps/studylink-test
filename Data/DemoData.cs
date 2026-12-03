using StudyLink.Api;
using StudyLink.Models;

namespace StudyLink.Data;

/// <summary>
/// Données de démonstration (comptes fictifs, créneaux, messages).
/// Insérées au premier démarrage si la base est vide et que Demo:Seed = true.
/// Tous les comptes fictifs ont le mot de passe "studylink".
/// </summary>
public static class DemoData
{
    public static async Task SeedAsync(StudyLinkContext db)
    {
        if (db.Users.Any()) return;

        var now = DateTime.UtcNow;
        DateTime Ago(int minutes) => now.AddMinutes(-minutes);
        var today = DateOnly.FromDateTime(Clock.Now);
        DateOnly AddDays(int n) => today.AddDays(n);
        DateOnly NextFriday()
        {
            var d = today.AddDays(2);
            while (d.DayOfWeek != DayOfWeek.Friday) d = d.AddDays(1);
            return d;
        }
        TimeOnly T(string hm) => TimeOnly.Parse(hm);

        User U(string prenom, string nom, string annee, string genre, string bio, string[] aide, string[] besoin)
        {
            var u = new User
            {
                Prenom = prenom, Nom = nom, Annee = annee, Genre = genre, Bio = bio,
                Email = (RemoveAccents(prenom) + "." + RemoveAccents(nom)).ToLowerInvariant() + "@ensc.fr",
                CreatedAt = Ago(60 * 24 * 30)
            };
            u.PasswordHash = ApiEndpoints.HashPassword(u, "studylink");
            foreach (var m in aide) u.Subjects.Add(new UserSubject { Kind = "aide", Matiere = m });
            foreach (var m in besoin) u.Subjects.Add(new UserSubject { Kind = "besoin", Matiere = m });
            return u;
        }

        var helia = U("Hélia", "Usandisaga", "2A", "f", "En 2A, à l'aise en psycho cognitive, un peu moins en traitement du signal 😅",
            new[] { "Psychologie cognitive", "Anglais" }, new[] { "Traitement du signal", "Mathématiques" });
        var lea = U("Léa", "Dubois", "3A", "f", "Maths et stats, j'adore expliquer !", new[] { "Mathématiques", "Statistiques" }, Array.Empty<string>());
        var yanis = U("Yanis", "Benali", "3A", "m", "", new[] { "Informatique" }, new[] { "Statistiques" });
        var emma = U("Emma", "Laurent", "2A", "f", "Dev web & algo.", new[] { "Informatique" }, new[] { "Neurosciences" });
        var hugo = U("Hugo", "Moreau", "3A", "m", "", new[] { "Sciences cognitives", "Ergonomie" }, new[] { "Anglais" });
        var ines = U("Inès", "Bernard", "2A", "f", "", new[] { "Communication" }, new[] { "Informatique" });
        var noah = U("Noah", "Petit", "3A", "m", "", new[] { "Physique" }, new[] { "Traitement du signal" });
        db.Users.AddRange(helia, lea, yanis, emma, hugo, ines, noah);
        await db.SaveChangesAsync();

        var fri = NextFriday();
        Slot S(string type, User auteur, string matiere, string annee, DateOnly date, string debut, string fin, string lieu, string details) => new()
        {
            Type = type, AuteurId = auteur.Id, Matiere = matiere, Annee = annee, Date = date, Debut = T(debut), Fin = T(fin),
            Lieu = lieu, Details = details, Statut = "ouvert", CreatedAt = Ago(60 * 24 * 2)
        };

        db.Slots.AddRange(
            S("offre", lea, "Mathématiques", "1A", fri, "14:00", "15:00", "Bibliothèque",
                "Révisions d'algèbre linéaire : matrices, déterminants, diagonalisation. Amène tes exercices !"),
            S("demande", yanis, "Statistiques", "3A", fri, "17:00", "18:00", "Salle de travail",
                "Je bloque sur les tests d'hypothèse et l'ANOVA pour le projet de stats."),
            S("offre", emma, "Informatique", "1A", fri, "09:00", "10:30", "Bibliothèque",
                "Bases de C# : boucles, tableaux, classes. Idéal avant le premier TP noté."),
            S("offre", hugo, "Sciences cognitives", "2A", fri, "14:00", "15:00", "Foyer",
                "Mémoire de travail, attention, modèles de Baddeley : on refait le cours ensemble."),
            S("demande", ines, "Informatique", "2A", fri, "14:30", "15:30", "En ligne (visio)",
                "Besoin d'aide sur les requêtes SQL (jointures) pour le projet BDD."),
            S("demande", noah, "Traitement du signal", "3A", fri, "10:00", "11:00", "Bibliothèque",
                "Transformée de Fourier et filtrage, je n'arrive pas à faire les exos du TD 4."),
            S("offre", helia, "Psychologie cognitive", "1A", AddDays(9), "12:30", "13:30", "Bibliothèque",
                "Perception et attention : je repasse les points clés du partiel."));

        var past1 = S("offre", emma, "Informatique", "2A", AddDays(-2), "16:00", "17:00", "Bibliothèque", "Programmation orientée objet : héritage et interfaces.");
        past1.ReservedById = helia.Id; past1.Statut = "reserve";
        var past2 = S("offre", lea, "Mathématiques", "2A", AddDays(-12), "10:00", "11:00", "Bibliothèque", "Probabilités.");
        past2.ReservedById = helia.Id; past2.Statut = "termine"; past2.Rating = 5; past2.Feedback = "Super clair, merci Léa !"; past2.ValidatedById = helia.Id;
        db.Slots.AddRange(past1, past2);

        var cEmma = new Conversation
        {
            Participants =
            {
                new ConversationParticipant { UserId = helia.Id, LastReadAt = Ago(60 * 26) },
                new ConversationParticipant { UserId = emma.Id, LastReadAt = Ago(5) }
            },
            Messages =
            {
                new Message { FromUserId = null, Text = "Hélia a réservé le créneau Informatique d'Emma.", At = Ago(60 * 24 * 4) },
                new Message { FromUserId = emma.Id, Text = "Coucou Hélia ! On se retrouve à la bibli ?", At = Ago(60 * 24 * 4 - 10) },
                new Message { FromUserId = helia.Id, Text = "Oui parfait, je ramène mon TP sur l'héritage 🙂", At = Ago(60 * 24 * 4 - 20) },
                new Message { FromUserId = emma.Id, Text = "Top ! Tu peux valider la séance sur StudyLink quand tu as un moment ?", At = Ago(60 * 25) }
            }
        };
        var cLea = new Conversation
        {
            Participants =
            {
                new ConversationParticipant { UserId = helia.Id, LastReadAt = Ago(60 * 24 * 10) },
                new ConversationParticipant { UserId = lea.Id, LastReadAt = Ago(60 * 24 * 10) }
            },
            Messages =
            {
                new Message { FromUserId = helia.Id, Text = "Merci encore pour la séance de probas !", At = Ago(60 * 24 * 11) },
                new Message { FromUserId = lea.Id, Text = "Avec plaisir, n'hésite pas si tu as d'autres questions 😊", At = Ago(60 * 24 * 11 - 30) }
            }
        };
        db.Conversations.AddRange(cEmma, cLea);
        await db.SaveChangesAsync();

        db.Notifications.AddRange(
            new Notification { UserId = helia.Id, Text = "Emma Laurent t'a envoyé un message.", Link = "messagerie.html?c=" + cEmma.Id, At = Ago(60 * 25) },
            new Notification { UserId = helia.Id, Text = "N'oublie pas de valider ta séance d'Informatique avec Emma.", Link = "seances.html", At = Ago(60 * 20) },
            new Notification { UserId = helia.Id, Text = "Bienvenue sur StudyLink, Hélia !", Link = "espace.html", At = Ago(60 * 24 * 30), Read = true });
        await db.SaveChangesAsync();
    }

    static string RemoveAccents(string s)
    {
        var normalized = s.Normalize(System.Text.NormalizationForm.FormD);
        var chars = normalized.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
        return new string(chars.ToArray()).Normalize(System.Text.NormalizationForm.FormC);
    }
}
