# StudyLink — version C# (ASP.NET Core + base de données)

Même site que la version HTML (mêmes pages, même design), mais les données sont
maintenant sur un **serveur C#** relié à une **vraie base de données** : tout le monde
voit les mêmes créneaux, les réservations et les messages passent d’un étudiant à l’autre,
et les mots de passe sont hachés.

```
StudyLink.Web/
├── Program.cs              → démarrage : choix de la BDD, connexion (cookie), fichiers du site
├── appsettings.json        → CONFIG : moteur de BDD + chaîne de connexion
├── Models/Entities.cs      → les tables (User, Slot, Conversation, Message, Notification…)
├── Data/StudyLinkContext.cs→ EF Core : relations, index, tailles de colonnes
├── Data/DemoData.cs        → comptes et créneaux de démo (mot de passe : studylink)
├── Api/ApiEndpoints.cs     → toutes les routes /api/... (règles métier)
├── Api/Dto.cs              → format JSON envoyé au site
└── wwwroot/                → le site (HTML / CSS / JS) — seul js/store.js a vraiment changé
```

## 1. Lancer en local

Prérequis : le **SDK .NET 10** (https://dotnet.microsoft.com/download).
Vérifier avec `dotnet --version` (doit afficher 10.x).

```bash
cd StudyLink.Web
dotnet run
```

Puis ouvrir http://localhost:5080. Avec Visual Studio : ouvrir `StudyLink.Web.csproj` et F5.

Au premier lancement, le fichier `studylink.db` (SQLite) est créé avec les tables et les
données de démo. Compte de démo : `helia.usandisaga@ensc.fr` / `studylink`.
Pour repartir de zéro : arrêter le serveur et supprimer `studylink.db`.

> Pas de SDK 10 ? Avec le SDK 8 : remplacer `net10.0` par `net8.0` et les versions `10.*`
> par `8.*` dans `StudyLink.Web.csproj`.

## 2. Brancher une autre base de données (pour le pote BDD 👋)

Tout se passe dans `appsettings.json` : `Database:Provider` + `ConnectionStrings:StudyLink`.

| Moteur | Provider | Exemple de chaîne de connexion |
|---|---|---|
| SQLite (défaut) | `Sqlite` | `Data Source=studylink.db` |
| MySQL / MariaDB | `MySql` | `Server=localhost;Database=studylink;User=studylink;Password=xxx;` |
| SQL Server | `SqlServer` | `Server=localhost;Database=StudyLink;Trusted_Connection=True;TrustServerCertificate=True` |
| PostgreSQL | `PostgreSQL` | `Host=localhost;Database=studylink;Username=studylink;Password=xxx` |

Au démarrage, `EnsureCreated()` crée les tables si la base est vide.
La base (vide) doit exister et l’utilisateur doit avoir le droit de créer des tables.

**Le schéma** est défini en C# dans `Models/Entities.cs` (Code First) :

| Table | Rôle |
|---|---|
| `Users` | étudiants (email unique, `PasswordHash`, année, bio…) |
| `UserSubjects` | matières où l’étudiant aide (`Kind = aide`) ou a besoin d’aide (`Kind = besoin`) |
| `Slots` | créneaux : `Type` offre/demande, `AuteurId`, `ReservedById`, `Statut` ouvert/reserve/termine/annule, note |
| `Conversations` + `ConversationParticipants` | conversations à 2 + date de dernière lecture de chacun |
| `Messages` | `FromUserId` NULL = message automatique |
| `Notifications` | notifications par étudiant |

**S’il a déjà son propre schéma** : deux possibilités.
- Adapter les noms dans `Data/StudyLinkContext.cs`, par ex. `e.ToTable("etudiant")` et
  `e.Property(u => u.Prenom).HasColumnName("prenom_etu")` — le reste du code ne change pas.
- Ou générer les classes depuis sa base existante :
  `dotnet tool install -g dotnet-ef` puis
  `dotnet ef dbcontext scaffold "<chaîne>" Microsoft.EntityFrameworkCore.SqlServer -o Scaffold`
  (remplacer le fournisseur par `MySql.EntityFrameworkCore`, `Npgsql.EntityFrameworkCore.PostgreSQL`…).

**Migrations** (pour faire évoluer le schéma sans tout effacer) : remplacer
`db.Database.EnsureCreated()` par `db.Database.Migrate()` dans `Program.cs`, puis
`dotnet ef migrations add Initial` et `dotnet ef database update`.

## 3. L’API (si on veut la tester avec Postman / Swagger)

Toutes les réponses sont du JSON `{ "ok": true, ... }` ou `{ "ok": false, "error": "...", "field": "..." }`.
Connexion par cookie (`studylink_auth`).

| Méthode | Route | Rôle |
|---|---|---|
| GET | `/api/state` | données de l’étudiant connecté (profil, créneaux, conversations, notifications) |
| POST | `/api/auth/register` · `/api/auth/login` · `/api/auth/logout` | compte |
| PUT | `/api/me` · `/api/me/password` | profil, mot de passe |
| POST | `/api/slots` | publier un cours ou une demande |
| POST | `/api/slots/{id}/reserve` · `/cancel` · `/complete` | réserver, annuler, valider (+ note) |
| POST | `/api/conversations` · `/api/conversations/{id}/messages` · `/read` | messagerie |
| POST | `/api/notifications/read-all` · `/api/notifications/{id}/read` | notifications |

Si deux étudiants réservent le même créneau en même temps, un seul réussit
(mise à jour conditionnelle en base) ; l’autre reçoit « vient d’être réservé ».

## 4. Mettre en ligne

Ce qu’il faut : une machine qui fait tourner .NET 10 en continu, joignable par les testeurs.

**Render (ce qu’on utilise)** — le `Dockerfile` est prêt :
1. Mettre le dossier `StudyLink.Web` sur GitHub (dans le dépôt déjà relié à Render, ou un nouveau).
2. Render → **New → Postgres** → plan **Free** → créer, puis copier l’**Internal Database URL**.
3. Render → **New → Web Service** → choisir le dépôt → Language : **Docker**,
   Root Directory : `StudyLink.Web` (si le dossier n’est pas à la racine), plan **Free**.
4. Dans **Environment**, ajouter :
   - `ConnectionStrings__StudyLink` = l’Internal Database URL copiée (format `postgresql://…`, converti automatiquement)
   - `Demo__Seed` = `false` si on ne veut pas les comptes fictifs
5. **Create Web Service** → le lien `https://<nom>.onrender.com` est à envoyer aux testeurs.

⚠️ Offre gratuite : le site s’endort après 15 min sans visite (≈1 min pour se réveiller),
et la base Postgres gratuite expire après 30 jours. Ne PAS utiliser SQLite sur Render :
le fichier est effacé à chaque redémarrage.

**a) Serveur de l’école (Linux)** — si on a un accès SSH :
```bash
dotnet publish -c Release -o publish      # sur ton PC
# copier le dossier publish/ sur le serveur (scp, WinSCP…), puis sur le serveur :
ASPNETCORE_URLS=http://0.0.0.0:5080 dotnet StudyLink.Web.dll
```
Le serveur doit avoir le runtime ASP.NET Core 10 (ou publier en autonome :
`dotnet publish -c Release -r linux-x64 --self-contained -o publish`, aucun .NET requis sur le serveur).
Pour que ça tourne en permanence : un service `systemd` ou `screen`/`tmux`.
Si le site est servi derrière Apache/Nginx dans un sous-dossier (ex. `/studylink`),
mettre `"PathBase": "/studylink"` dans `appsettings.json`.

**b) Serveur Windows / IIS** : installer le « ASP.NET Core Hosting Bundle » sur le serveur,
puis `dotnet publish -c Release -o publish` et pointer un site IIS sur ce dossier.

**c) Le serveur de l’école ne fait qu’héberger des fichiers (pas de .NET)** :
on ne peut pas y mettre la partie C#. Il faut alors un hébergeur .NET, par ex.
Azure App Service (offre gratuite F1, crédits « Azure for Students »)
ou n’importe quel hébergeur Docker (le `Dockerfile` est fourni).

**d) Dépannage pour une séance de test** : lancer sur un PC portable connecté au réseau
de l’école : `dotnet run --urls http://0.0.0.0:5080 --environment Production`,
autoriser le pare-feu Windows, et donner aux testeurs l’adresse `http://<IP du PC>:5080`
(`ipconfig` pour trouver l’IP). Ne marche que si le réseau autorise les connexions
entre appareils (souvent bloqué sur eduroam / le Wi-Fi invités).

### Avant de mettre en ligne
- `Demo:AllowReset` doit rester à `false` en production (sinon n’importe qui peut tout effacer).
- `Demo:Seed` : `true` = les comptes fictifs (Léa, Emma…) et leurs créneaux sont créés au
  premier lancement ; mettre `false` pour une base vide avec uniquement les vrais testeurs.
- Le site doit être en **HTTPS** dès qu’il est public (mots de passe envoyés au serveur).
