using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StudyLink.Data;
using StudyLink.Models;

namespace StudyLink.Api;

/// <summary>
/// Toutes les routes /api/... appelées par js/store.js.
/// Réponses : { ok: true, ... } ou { ok: false, error: "message", field: "champ" }.
/// </summary>
public static class ApiEndpoints
{
    public static readonly string[] Matieres =
    {
        "Mathématiques", "Statistiques", "Informatique", "Sciences cognitives",
        "Traitement du signal", "Psychologie cognitive", "Ergonomie", "IHM",
        "Neurosciences", "Électronique", "Physique", "Anglais",
        "Gestion de projet", "Communication"
    };
    public static readonly string[] Lieux = { "Bibliothèque", "Salle de travail", "Foyer", "En ligne (visio)" };
    public static readonly string[] Annees = { "1A", "2A", "3A" };

    static readonly PasswordHasher<User> Hasher = new();
    static readonly Regex EnscEmail = new(@"^[^\s@]+@ensc\.fr$", RegexOptions.IgnoreCase);

    public static void MapStudyLinkApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- État complet pour l'utilisateur connecté ----------
        api.MapGet("/state", GetState);

        // ---------- Authentification ----------
        api.MapPost("/auth/login", Login);
        api.MapPost("/auth/register", Register);
        api.MapPost("/auth/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new { ok = true });
        });

        // ---------- Routes réservées aux connectés ----------
        var auth = app.MapGroup("/api").RequireAuthorization();

        auth.MapPut("/me", UpdateProfile);
        auth.MapPut("/me/password", ChangePassword);
        auth.MapPost("/me/delete", DeleteAccount);

        auth.MapPost("/slots", CreateSlot);
        auth.MapPost("/slots/{id:int}/reserve", ReserveSlot);
        auth.MapPost("/slots/{id:int}/cancel", CancelSlot);
        auth.MapPost("/slots/{id:int}/complete", CompleteSlot);

        auth.MapPost("/conversations", GetOrCreateConversation);
        auth.MapPost("/conversations/{id:int}/messages", SendMessage);
        auth.MapPost("/conversations/{id:int}/read", MarkConversationRead);

        auth.MapPost("/notifications/read-all", MarkAllNotificationsRead);
        auth.MapPost("/notifications/{id:int}/read", MarkNotificationRead);

        // Remise à zéro de la démo (désactivée sauf si Demo:AllowReset = true)
        api.MapPost("/demo/reset", ResetDemo);

        // Vider complètement la base (désactivé sauf si la variable Admin__ResetKey est définie)
        api.MapPost("/admin/reset", ResetDatabase);
    }

    // =====================================================================
    //  Outils
    // =====================================================================
    static int? CurrentUserId(HttpContext http)
    {
        var v = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(v, out var id) ? id : null;
    }
    static int Me(HttpContext http) => CurrentUserId(http) ?? throw new InvalidOperationException("Non connecté");

    static IResult Fail(string error, string? field = null, int status = 400) =>
        Results.Json(new { ok = false, error, field }, statusCode: status);

    static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
    static string FullName(User? u) => u == null ? "Utilisateur supprimé" : u.Prenom + " " + u.Nom;

    static readonly string[] Jours = { "Dimanche", "Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi" };
    static readonly string[] MoisCourts = { "janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc." };
    static string FmtShort(DateOnly d) => $"{Jours[(int)d.DayOfWeek]} {d.Day} {MoisCourts[d.Month - 1]}";

    static void Notify(StudyLinkContext db, int userId, string text, string link) =>
        db.Notifications.Add(new Notification { UserId = userId, Text = text, Link = link, At = DateTime.UtcNow });

    static async Task SignIn(HttpContext http, User u)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, u.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, u.Email)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true });
    }

    public static string HashPassword(User u, string password) => Hasher.HashPassword(u, password);

    /// <summary>Retrouve (ou crée) la conversation entre deux étudiants.</summary>
    static async Task<Conversation> ConversationWith(StudyLinkContext db, int a, int b)
    {
        var c = await db.Conversations.Include(x => x.Participants)
            .FirstOrDefaultAsync(x => x.Participants.Any(p => p.UserId == a) && x.Participants.Any(p => p.UserId == b));
        if (c != null) return c;
        c = new Conversation
        {
            Participants = { new ConversationParticipant { UserId = a }, new ConversationParticipant { UserId = b } }
        };
        db.Conversations.Add(c);
        await db.SaveChangesAsync();
        return c;
    }

    // =====================================================================
    //  État
    // =====================================================================
    static async Task<IResult> GetState(HttpContext http, StudyLinkContext db)
    {
        var meId = CurrentUserId(http);
        if (meId == null) return Results.Ok(new { me = (object?)null });

        var users = await db.Users.AsNoTracking().Include(u => u.Subjects).ToListAsync();
        var me = users.FirstOrDefault(u => u.Id == meId);
        if (me == null)
        {
            // Compte supprimé entre-temps : on déconnecte
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new { me = (object?)null });
        }

        var today = DateOnly.FromDateTime(Clock.Now);
        var id = meId.Value;
        // Mes créneaux + les créneaux encore ouverts des autres (pas les réservations des autres)
        var slots = await db.Slots.AsNoTracking()
            .Where(s => s.AuteurId == id || s.ReservedById == id || (s.Statut == "ouvert" && s.ReservedById == null && s.Date >= today))
            .ToListAsync();
        var convs = await db.Conversations.AsNoTracking()
            .Include(c => c.Participants).Include(c => c.Messages)
            .Where(c => c.Participants.Any(p => p.UserId == id))
            .AsSplitQuery()
            .ToListAsync();
        var notifs = await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == id)
            .OrderByDescending(n => n.At).Take(50)
            .ToListAsync();

        return Results.Ok(new
        {
            me = Dto.User(me, withEmail: true),
            users = users.Select(u => Dto.User(u, withEmail: u.Id == id)),
            slots = slots.Select(Dto.Slot),
            conversations = convs.Select(Dto.Conversation),
            notifications = notifs.Select(Dto.Notification),
            serverTime = Dto.Iso(DateTime.UtcNow)
        });
    }

    // =====================================================================
    //  Authentification
    // =====================================================================
    static async Task<IResult> Login(LoginRequest req, HttpContext http, StudyLinkContext db)
    {
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Email == email);
        if (u == null || string.IsNullOrEmpty(req.Password) ||
            Hasher.VerifyHashedPassword(u, u.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
            return Fail("Adresse mail ou mot de passe incorrect.");
        await SignIn(http, u);
        return Results.Ok(new { ok = true, user = new { id = u.Id, prenom = u.Prenom } });
    }

    static async Task<IResult> Register(RegisterRequest req, HttpContext http, StudyLinkContext db)
    {
        var prenom = (req.Prenom ?? "").Trim();
        var nom = (req.Nom ?? "").Trim();
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var password = req.Password ?? "";
        var annee = req.Annee ?? "";

        if (prenom.Length == 0) return Fail("Indique ton prénom.", "prenom");
        if (nom.Length == 0) return Fail("Indique ton nom.", "nom");
        if (!Annees.Contains(annee)) return Fail("Choisis ton année d’étude.", "annee");
        if (!EnscEmail.IsMatch(email)) return Fail("Utilise ton adresse étudiante @ensc.fr.", "email");
        if (password.Length < 8) return Fail("8 caractères minimum.", "password");
        if (await db.Users.AnyAsync(x => x.Email == email)) return Fail("Un compte existe déjà avec cette adresse.", "email");

        var u = new User { Prenom = Cap(prenom), Nom = Cap(nom), Email = email, Annee = annee, CreatedAt = DateTime.UtcNow };
        u.PasswordHash = Hasher.HashPassword(u, password);
        db.Users.Add(u);
        await db.SaveChangesAsync();

        Notify(db, u.Id, "Bienvenue sur StudyLink, " + u.Prenom + " ! Complète ton profil pour trouver plus facilement un échange.", "profil.html");
        await db.SaveChangesAsync();

        await SignIn(http, u);
        return Results.Ok(new { ok = true, user = new { id = u.Id, prenom = u.Prenom } });
    }

    // =====================================================================
    //  Profil
    // =====================================================================
    static async Task<IResult> UpdateProfile(ProfileRequest req, HttpContext http, StudyLinkContext db)
    {
        var u = await db.Users.Include(x => x.Subjects).FirstAsync(x => x.Id == Me(http));
        var prenom = (req.Prenom ?? "").Trim();
        var nom = (req.Nom ?? "").Trim();
        if (prenom.Length == 0) return Fail("Requis.", "prenom");
        if (nom.Length == 0) return Fail("Requis.", "nom");

        u.Prenom = prenom;
        u.Nom = nom;
        if (Annees.Contains(req.Annee ?? "")) u.Annee = req.Annee!;
        u.Genre = req.Genre is "f" or "m" ? req.Genre! : "";
        u.Bio = (req.Bio ?? "").Trim();

        db.UserSubjects.RemoveRange(u.Subjects);
        foreach (var m in (req.Aide ?? new()).Distinct()) u.Subjects.Add(new UserSubject { Kind = "aide", Matiere = m });
        foreach (var m in (req.Besoin ?? new()).Distinct()) u.Subjects.Add(new UserSubject { Kind = "besoin", Matiere = m });

        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    static async Task<IResult> ChangePassword(PasswordRequest req, HttpContext http, StudyLinkContext db)
    {
        var u = await db.Users.FirstAsync(x => x.Id == Me(http));
        if (string.IsNullOrEmpty(req.OldPassword) ||
            Hasher.VerifyHashedPassword(u, u.PasswordHash, req.OldPassword) == PasswordVerificationResult.Failed)
            return Fail("Mot de passe incorrect.", "old");
        if ((req.NewPassword ?? "").Length < 8) return Fail("8 caractères minimum.", "new");
        u.PasswordHash = Hasher.HashPassword(u, req.NewPassword!);
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    /// <summary>Suppression définitive du compte et des données personnelles (RGPD).</summary>
    static async Task<IResult> DeleteAccount(DeleteAccountRequest req, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        var u = await db.Users.FirstAsync(x => x.Id == me);
        if (string.IsNullOrEmpty(req.Password) ||
            Hasher.VerifyHashedPassword(u, u.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
            return Fail("Mot de passe incorrect.", "password");

        var now = Clock.Now;

        // Séances que j'avais réservées : elles redeviennent disponibles pour leur auteur
        var reservees = await db.Slots.Where(x => x.ReservedById == me).ToListAsync();
        foreach (var s in reservees)
        {
            if (s.Statut == "reserve" && s.Start > now)
            {
                Notify(db, s.AuteurId, $"La séance « {s.Matiere} » du {FmtShort(s.Date)} est annulée : l'autre étudiant a supprimé son compte. Ton créneau est de nouveau visible.", "seances.html");
                s.Statut = "ouvert";
            }
            s.ReservedById = null;
        }

        // Mes annonces : on prévient les inscrits des séances à venir, puis on les supprime
        var miennes = await db.Slots.Where(x => x.AuteurId == me).ToListAsync();
        foreach (var s in miennes.Where(x => x.ReservedById != null && x.Statut == "reserve" && x.Start > now))
            Notify(db, s.ReservedById!.Value, $"La séance « {s.Matiere} » du {FmtShort(s.Date)} est annulée : l'autre étudiant a supprimé son compte.", "seances.html");
        db.Slots.RemoveRange(miennes);

        // Mes conversations (messages et participants supprimés en cascade)
        var convs = await db.Conversations.Include(c => c.Participants).Include(c => c.Messages)
            .Where(c => c.Participants.Any(p => p.UserId == me)).ToListAsync();
        db.Conversations.RemoveRange(convs);

        // Matières et notifications sont supprimées en cascade avec le compte
        db.Users.Remove(u);
        await db.SaveChangesAsync();

        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Ok(new { ok = true });
    }

    // =====================================================================
    //  Créneaux
    // =====================================================================
    static async Task<IResult> CreateSlot(SlotRequest req, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        if (req.Type is not ("offre" or "demande")) return Fail("Type de créneau invalide.");
        var matiere = (req.Matiere ?? "").Trim();
        if (matiere.Length == 0) return Fail("Indique la matière.", "matiere");
        matiere = Matieres.FirstOrDefault(m => string.Equals(m, matiere, StringComparison.OrdinalIgnoreCase)) ?? matiere;
        // L'année n'est plus demandée pour « Proposer de l'aide » : on prend celle de l'auteur
        var auteur = await db.Users.FirstAsync(x => x.Id == me);
        var annee = Annees.Contains(req.Annee ?? "") ? req.Annee! : auteur.Annee;
        if (!DateOnly.TryParseExact(req.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return Fail("Choisis une date.", "date");
        if (!TimeOnly.TryParseExact(req.Debut, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var debut))
            return Fail("Heure de début requise.", "debut");
        if (!TimeOnly.TryParseExact(req.Fin, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fin))
            return Fail("Heure de fin requise.", "fin");
        if (fin <= debut) return Fail("La fin doit être après le début.", "fin");
        if (date.ToDateTime(debut) <= Clock.Now) return Fail("Cet horaire est déjà passé.", "debut");
        var lieu = (req.Lieu ?? "").Trim();
        if (lieu.Length == 0) return Fail("Choisis un lieu.", "lieu");
        var details = (req.Details ?? "").Trim();
        if (req.Type == "demande" && details.Length == 0) return Fail("Explique en quelques mots ce qui te bloque.", "details");

        var s = new Slot
        {
            Type = req.Type!, AuteurId = me, Matiere = matiere, Annee = annee, Date = date, Debut = debut, Fin = fin,
            Lieu = lieu, Details = details, Statut = "ouvert", CreatedAt = DateTime.UtcNow
        };
        db.Slots.Add(s);

        // Notifications : confirmation pour l'auteur + étudiants intéressés par la matière
        var quand = FmtShort(date) + " à " + Dto.Hm(debut);
        var offre = s.Type == "offre";
        Notify(db, me, offre
            ? $"Ton aide en {matiere} du {quand} est publiée."
            : $"Ta demande d'aide en {matiere} du {quand} est publiée.", "seances.html");
        var kind = offre ? "besoin" : "aide";   // une aide proposée intéresse ceux qui ont besoin, et inversement
        var interesses = await db.UserSubjects.AsNoTracking()
            .Where(x => x.Kind == kind && x.UserId != me)
            .Select(x => new { x.UserId, x.Matiere })
            .ToListAsync();
        var lien = "creneaux.html?tab=" + s.Type + "&matiere=" + Uri.EscapeDataString(matiere);
        foreach (var uid in interesses
                     .Where(x => string.Equals(x.Matiere, matiere, StringComparison.OrdinalIgnoreCase))
                     .Select(x => x.UserId).Distinct().Take(100))
        {
            Notify(db, uid, offre
                ? $"Nouvelle aide proposée en {matiere} par {FullName(auteur)} ({quand})."
                : $"{FullName(auteur)} cherche de l'aide en {matiere} ({quand}).", lien);
        }

        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, slot = Dto.Slot(s) });
    }

    static async Task<IResult> ReserveSlot(int id, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        var s = await db.Slots.FirstOrDefaultAsync(x => x.Id == id);
        if (s == null || s.Statut != "ouvert" || s.ReservedById != null || s.End < Clock.Now)
            return Fail("Ce créneau n'est plus disponible.");
        if (s.AuteurId == me) return Fail("Tu ne peux pas réserver ton propre créneau.");

        // Mise à jour conditionnelle : si deux étudiants cliquent en même temps, un seul gagne.
        var updated = await db.Slots
            .Where(x => x.Id == id && x.Statut == "ouvert" && x.ReservedById == null)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.ReservedById, (int?)me).SetProperty(p => p.Statut, "reserve"));
        if (updated == 0) return Fail("Ce créneau vient d'être réservé par quelqu'un d'autre.");
        s.ReservedById = me;
        s.Statut = "reserve";

        var meU = await db.Users.FirstAsync(x => x.Id == me);
        var quand = FmtShort(s.Date) + " à " + Dto.Hm(s.Debut);
        Notify(db, s.AuteurId, s.Type == "offre"
            ? $"{FullName(meU)} a réservé ton créneau {s.Matiere} du {quand}."
            : $"{FullName(meU)} propose de t'aider en {s.Matiere} le {quand}.", "seances.html");

        var c = await ConversationWith(db, me, s.AuteurId);
        db.Messages.Add(new Message
        {
            ConversationId = c.Id,
            FromUserId = null,
            Text = (s.Type == "offre" ? meU.Prenom + " a réservé le créneau " : meU.Prenom + " a accepté d'aider sur ")
                   + s.Matiere + " · " + FmtShort(s.Date) + " · " + Dto.Hm(s.Debut) + ".",
            At = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, slot = Dto.Slot(s) });
    }

    static async Task<IResult> CancelSlot(int id, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        var s = await db.Slots.FirstOrDefaultAsync(x => x.Id == id);
        if (s == null) return Fail("Créneau introuvable.", status: 404);
        var meU = await db.Users.FirstAsync(x => x.Id == me);

        if (s.ReservedById == me)
        {
            // Je me désinscris : le créneau redevient disponible
            s.ReservedById = null;
            s.Statut = s.End < Clock.Now ? "annule" : "ouvert";
            Notify(db, s.AuteurId, $"{FullName(meU)} a annulé sa participation à « {s.Matiere} » du {FmtShort(s.Date)}. Ton créneau est de nouveau visible.", "seances.html");
            var auteurU = await db.Users.FirstOrDefaultAsync(x => x.Id == s.AuteurId);
            Notify(db, me, $"Tu as annulé ta participation à « {s.Matiere} » du {FmtShort(s.Date)}. {(auteurU != null ? auteurU.Prenom + " a été prévenu(e)." : "")}", "seances.html");
        }
        else if (s.AuteurId == me)
        {
            // Je supprime ma publication
            if (s.ReservedById != null)
                Notify(db, s.ReservedById.Value, $"{FullName(meU)} a annulé le créneau « {s.Matiere} » du {FmtShort(s.Date)}.", "seances.html");
            Notify(db, me, s.ReservedById != null
                ? $"Tu as annulé « {s.Matiere} » du {FmtShort(s.Date)}. L'autre étudiant a été prévenu."
                : $"Ton annonce « {s.Matiere} » du {FmtShort(s.Date)} a bien été retirée.", "seances.html");
            s.Statut = "annule";
        }
        else return Fail("Ce créneau ne te concerne pas.", status: 403);

        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    static async Task<IResult> CompleteSlot(int id, CompleteRequest req, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        var s = await db.Slots.FirstOrDefaultAsync(x => x.Id == id);
        if (s == null) return Fail("Créneau introuvable.", status: 404);
        if (s.AuteurId != me && s.ReservedById != me) return Fail("Ce créneau ne te concerne pas.", status: 403);
        if (s.Statut != "reserve") return Fail("Cette séance ne peut pas être validée.");
        if (s.Start > Clock.Now) return Fail("La séance n'a pas encore commencé.");

        s.Statut = "termine";
        s.ValidatedById = me;
        if (s.LearnerId == me && req.Rating is >= 1 and <= 5) s.Rating = req.Rating;
        s.Feedback = (req.Feedback ?? "").Trim();

        var other = s.AuteurId == me ? s.ReservedById : s.AuteurId;
        if (other != null)
        {
            var meU = await db.Users.FirstAsync(x => x.Id == me);
            Notify(db, other.Value, $"{FullName(meU)} a validé la séance « {s.Matiere} ». Merci pour l'échange !", "seances.html");
        }
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // =====================================================================
    //  Messagerie
    // =====================================================================
    static async Task<IResult> GetOrCreateConversation(NewConversationRequest req, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        if (req.OtherUserId == me || !await db.Users.AnyAsync(u => u.Id == req.OtherUserId))
            return Fail("Étudiant introuvable.");
        var c = await ConversationWith(db, me, req.OtherUserId);
        return Results.Ok(new { ok = true, id = c.Id });
    }

    static async Task<IResult> SendMessage(int id, MessageRequest req, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        var text = (req.Text ?? "").Trim();
        if (text.Length == 0) return Fail("Message vide.");
        if (text.Length > 4000) text = text[..4000];

        var c = await db.Conversations.Include(x => x.Participants).FirstOrDefaultAsync(x => x.Id == id);
        if (c == null || c.Participants.All(p => p.UserId != me)) return Fail("Conversation introuvable.", status: 404);

        var now = DateTime.UtcNow;
        db.Messages.Add(new Message { ConversationId = id, FromUserId = me, Text = text, At = now });
        c.Participants.First(p => p.UserId == me).LastReadAt = now;

        // Notification pour le destinataire (une seule non lue par conversation)
        var meU = await db.Users.FirstAsync(x => x.Id == me);
        var link = "messagerie.html?c=" + id;
        foreach (var p in c.Participants.Where(p => p.UserId != me))
        {
            var already = await db.Notifications.AnyAsync(n => n.UserId == p.UserId && n.Link == link && !n.Read);
            if (!already) Notify(db, p.UserId, $"{FullName(meU)} t'a envoyé un message.", link);
        }
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    static async Task<IResult> MarkConversationRead(int id, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        var p = await db.ConversationParticipants.FirstOrDefaultAsync(x => x.ConversationId == id && x.UserId == me);
        if (p == null) return Fail("Conversation introuvable.", status: 404);
        p.LastReadAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true });
    }

    // =====================================================================
    //  Notifications
    // =====================================================================
    static async Task<IResult> MarkAllNotificationsRead(HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        await db.Notifications.Where(n => n.UserId == me && !n.Read).ExecuteUpdateAsync(x => x.SetProperty(n => n.Read, true));
        return Results.Ok(new { ok = true });
    }

    static async Task<IResult> MarkNotificationRead(int id, HttpContext http, StudyLinkContext db)
    {
        var me = Me(http);
        await db.Notifications.Where(n => n.Id == id && n.UserId == me).ExecuteUpdateAsync(x => x.SetProperty(n => n.Read, true));
        return Results.Ok(new { ok = true });
    }

    // =====================================================================
    //  Démo
    // =====================================================================
    /// <summary>
    /// Vide toutes les tables (comptes, créneaux, messages, notifications).
    /// Protégé par la clé Admin:ResetKey (variable d'environnement Admin__ResetKey sur Render).
    /// </summary>
    static async Task<IResult> ResetDatabase(ResetRequest req, HttpContext http, StudyLinkContext db, IConfiguration config)
    {
        var key = config["Admin:ResetKey"] ?? "";
        if (key.Length < 12)
            return Fail("La remise à zéro est désactivée sur ce serveur (variable Admin__ResetKey absente ou trop courte).", status: 403);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(req.Key ?? ""), Encoding.UTF8.GetBytes(key)))
            return Fail("Clé incorrecte.", "key", 403);
        if (config.GetValue("Demo:Seed", true))
            return Fail("Mets d'abord la variable Demo__Seed à false sur Render : sinon les comptes de démo seraient recréés au prochain redémarrage.", status: 409);

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Messages.ExecuteDeleteAsync();
        await db.ConversationParticipants.ExecuteDeleteAsync();
        await db.Conversations.ExecuteDeleteAsync();
        await db.Notifications.ExecuteDeleteAsync();
        await db.Slots.ExecuteDeleteAsync();
        await db.UserSubjects.ExecuteDeleteAsync();
        await db.Users.ExecuteDeleteAsync();
        await tx.CommitAsync();

        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Ok(new { ok = true });
    }

    static async Task<IResult> ResetDemo(HttpContext http, StudyLinkContext db, IConfiguration config)
    {
        if (!config.GetValue<bool>("Demo:AllowReset"))
            return Fail("La réinitialisation est désactivée sur ce serveur.", status: 403);
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
        await DemoData.SeedAsync(db);
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Ok(new { ok = true });
    }
}

/// <summary>Heure locale de l'école (les créneaux sont saisis en heure de Paris).</summary>
public static class Clock
{
    public static TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Local;
    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);
}
