/* =========================================================
   StudyLink — accès aux données via l'API C# (ASP.NET Core)
   ---------------------------------------------------------
   Au chargement de chaque page, on récupère l'état de
   l'utilisateur connecté (GET api/state) et on le garde en
   mémoire : les fonctions de lecture (getUser, mySlots…)
   restent donc synchrones.
   Les actions (login, createSlot, reserveSlot…) envoient une
   requête au serveur puis rechargent l'état : elles renvoient
   une Promise.
   Les pages démarrent avec SL.onReady(function () { ... }).
   ========================================================= */
(function () {
  "use strict";

  var MATIERES = [
    "Mathématiques", "Statistiques", "Informatique", "Sciences cognitives",
    "Traitement du signal", "Psychologie cognitive", "Ergonomie", "IHM",
    "Neurosciences", "Électronique", "Physique", "Anglais",
    "Gestion de projet", "Communication"
  ];
  var LIEUX = ["Bibliothèque", "Salle de travail", "Foyer", "En ligne (visio)"];
  var ANNEES = ["1A", "2A", "3A"];

  /* ---------- Masquer la page tant que les données ne sont pas chargées ---------- */
  var hideStyle = document.createElement("style");
  hideStyle.textContent = "html.sl-loading body{visibility:hidden}";
  document.head.appendChild(hideStyle);
  document.documentElement.classList.add("sl-loading");
  function reveal() { document.documentElement.classList.remove("sl-loading"); }

  /* ---------- Appels HTTP ---------- */
  // Chemin relatif : fonctionne aussi si le site est publié dans un sous-dossier
  function api(method, path, body) {
    var opts = { method: method, credentials: "same-origin", headers: { "Accept": "application/json" } };
    if (body !== undefined) { opts.headers["Content-Type"] = "application/json"; opts.body = JSON.stringify(body); }
    return fetch("api/" + path, opts).then(function (r) {
      return r.json().catch(function () { return {}; }).then(function (j) {
        if (r.status === 401) return { ok: false, error: "Ta session a expiré, reconnecte-toi.", unauthorized: true };
        if (!r.ok && j.ok === undefined) return { ok: false, error: "Erreur du serveur (" + r.status + "). Réessaie dans un instant." };
        if (r.ok && j.ok === undefined) j.ok = true;
        return j;
      });
    }, function () {
      return { ok: false, error: "Impossible de joindre le serveur. Vérifie ta connexion." };
    });
  }

  /* ---------- Cache local de l'état ---------- */
  var cache = { me: null, users: [], slots: [], conversations: [], notifications: [] };
  var lastJSON = "";

  function S(v) { return v == null ? null : String(v); }
  function normalize(st) {
    // Les identifiants viennent de la BDD sous forme de nombres : on les passe en texte
    // pour que les comparaisons avec les attributs HTML (data-id, ?c=…) marchent.
    (st.users || []).forEach(function (u) { u.id = S(u.id); u.aide = u.aide || []; u.besoin = u.besoin || []; });
    if (st.me) { st.me.id = S(st.me.id); st.me.aide = st.me.aide || []; st.me.besoin = st.me.besoin || []; }
    (st.slots || []).forEach(function (s) { s.id = S(s.id); s.auteurId = S(s.auteurId); s.reservedBy = S(s.reservedBy); });
    (st.conversations || []).forEach(function (c) {
      c.id = S(c.id);
      c.participants = c.participants.map(S);
      c.lastRead = c.lastRead || {};
      c.messages.forEach(function (m) { m.id = S(m.id); m.from = S(m.from); });
    });
    (st.notifications || []).forEach(function (n) { n.id = S(n.id); n.userId = S(n.userId); });
    return st;
  }

  function refresh() {
    return fetch("api/state", { credentials: "same-origin", headers: { "Accept": "application/json" } })
      .then(function (r) { if (!r.ok) throw new Error("HTTP " + r.status); return r.text(); })
      .then(function (txt) {
        var changed = txt !== lastJSON; lastJSON = txt;
        var st = normalize(JSON.parse(txt));
        cache = {
          me: st.me ? (st.users || []).find(function (u) { return u.id === st.me.id; }) || st.me : null,
          users: st.users || [], slots: st.slots || [], conversations: st.conversations || [], notifications: st.notifications || []
        };
        if (cache.me && st.me.email) cache.me.email = st.me.email;
        return changed;
      });
  }

  /* ---------- Démarrage des pages ---------- */
  var authRequired = false, redirecting = false, loadError = null;
  var ready = refresh().then(function () {
    if (authRequired && !cache.me) {
      redirecting = true;
      var here = location.pathname.split("/").pop() + location.search;
      location.replace("connexion.html?next=" + encodeURIComponent(here));
    }
  }, function (e) { loadError = e; });
  // Filet de sécurité : la page s'affiche même si elle n'appelle pas SL.onReady
  ready.then(function () { if (!redirecting) setTimeout(reveal, 0); });

  function onReady(fn) {
    ready.then(function () {
      if (redirecting) return;
      if (loadError) { showLoadError(); return; }
      try { fn(); } finally { reveal(); }
    });
  }
  function showLoadError() {
    if (document.getElementById("sl-offline")) return;
    reveal();
    var d = document.createElement("div");
    d.id = "sl-offline";
    d.style.cssText = "position:fixed;inset:0;display:flex;align-items:center;justify-content:center;background:#fff;z-index:9999;font-family:sans-serif;text-align:center;padding:24px";
    d.innerHTML = "<div><h2 style='margin-bottom:10px'>Le serveur StudyLink ne répond pas</h2><p>Vérifie que le serveur C# est bien lancé (<code>dotnet run</code>), puis recharge la page.</p></div>";
    document.body.appendChild(d);
  }
  function requireAuth() { authRequired = true; }

  /* ---------- Rafraîchissement périodique (nouveaux messages, réservations…) ---------- */
  function poll(ms, onChange) {
    setInterval(function () {
      if (document.hidden) return;
      refresh().then(function (changed) { if (changed && onChange) onChange(); }, function () {});
    }, ms);
  }

  /* ---------- Utilisateurs / session ---------- */
  function getUser(id) { id = S(id); return cache.users.find(function (u) { return u.id === id; }) || null; }
  function currentUser() { return cache.me; }
  function fullName(u) { return u ? u.prenom + " " + u.nom : "Utilisateur supprimé"; }
  function shortName(u) { return u ? u.prenom + " " + u.nom.charAt(0) + "." : "?"; }
  function initials(u) { return u ? (u.prenom.charAt(0) + u.nom.charAt(0)).toUpperCase() : "?"; }
  function studentLabel(u) { return (u && u.genre === "m" ? "Étudiant" : u && u.genre === "f" ? "Étudiante" : "Étudiant(e)") + " · " + (u ? u.annee : ""); }

  function afterWrite(r) {
    // Après une action réussie, on recharge l'état depuis le serveur
    if (!r.ok) return Promise.resolve(r);
    return refresh().then(function () { return r; }, function () { return r; });
  }

  function login(email, password) {
    return api("POST", "auth/login", { email: email, password: password }).then(afterWrite);
  }
  function register(data) {
    return api("POST", "auth/register", data).then(afterWrite);
  }
  function logout() {
    api("POST", "auth/logout").then(function () { location.href = "index.html"; });
  }
  function updateUser(id, patch) {
    var u = cache.me || {};
    var body = {
      prenom: patch.prenom != null ? patch.prenom : u.prenom, nom: patch.nom != null ? patch.nom : u.nom,
      annee: patch.annee != null ? patch.annee : u.annee, genre: patch.genre != null ? patch.genre : u.genre,
      bio: patch.bio != null ? patch.bio : u.bio, aide: patch.aide || u.aide, besoin: patch.besoin || u.besoin
    };
    return api("PUT", "me", body).then(afterWrite);
  }
  function deleteAccount(password) {
    return api("POST", "me/delete", { password: password });
  }
  function changePassword(oldPassword, newPassword) {
    return api("PUT", "me/password", { oldPassword: oldPassword, newPassword: newPassword });
  }

  /* ---------- Dates ---------- */
  function pad(n) { return String(n).padStart(2, "0"); }
  function iso(d) { return d.getFullYear() + "-" + pad(d.getMonth() + 1) + "-" + pad(d.getDate()); }
  function today() { var d = new Date(); d.setHours(0, 0, 0, 0); return d; }
  function addDays(n) { var d = today(); d.setDate(d.getDate() + n); return iso(d); }
  var JOURS = ["Dimanche", "Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi"];
  var MOIS = ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"];
  var MOIS_C = ["janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc."];
  function parseISO(s) { var p = s.split("-"); return new Date(+p[0], +p[1] - 1, +p[2]); }
  function fmtShort(s) { var d = parseISO(s); return JOURS[d.getDay()] + " " + d.getDate() + " " + MOIS_C[d.getMonth()]; }
  function fmtLong(s) { var d = parseISO(s); return JOURS[d.getDay()] + " " + d.getDate() + " " + MOIS[d.getMonth()] + " " + d.getFullYear(); }
  function dayNum(s) { return parseISO(s).getDate(); }
  function monthShort(s) { return MOIS_C[parseISO(s).getMonth()].replace(".", ""); }
  function slotStart(sl) { var d = parseISO(sl.date); var t = sl.debut.split(":"); d.setHours(+t[0], +t[1]); return d; }
  function slotEnd(sl) { var d = parseISO(sl.date); var t = sl.fin.split(":"); d.setHours(+t[0], +t[1]); return d; }
  function isPast(sl) { return slotEnd(sl) < new Date(); }
  function hasStarted(sl) { return slotStart(sl) <= new Date(); }
  function relTime(isoStr) {
    var diff = (Date.now() - new Date(isoStr).getTime()) / 60000;
    if (diff < 1) return "à l'instant";
    if (diff < 60) return "il y a " + Math.round(diff) + " min";
    if (diff < 60 * 24) return "il y a " + Math.round(diff / 60) + " h";
    if (diff < 60 * 24 * 7) return "il y a " + Math.round(diff / 1440) + " j";
    var d = new Date(isoStr); return d.getDate() + " " + MOIS_C[d.getMonth()];
  }
  function clock(isoStr) { var d = new Date(isoStr); return pad(d.getHours()) + ":" + pad(d.getMinutes()); }

  /* ---------- Créneaux ---------- */
  function getSlot(id) { id = S(id); return cache.slots.find(function (s) { return s.id === id; }) || null; }
  function helperOf(sl) { return sl.type === "offre" ? sl.auteurId : sl.reservedBy; }
  function learnerOf(sl) { return sl.type === "offre" ? sl.reservedBy : sl.auteurId; }
  function otherOf(sl, me) { return sl.auteurId === me ? sl.reservedBy : sl.auteurId; }

  /** Créneaux ouverts et à venir. Avec includeMine, on garde aussi les siens (visibles mais non réservables). */
  function availableSlots(me, includeMine) {
    return cache.slots.filter(function (s) {
      return s.statut === "ouvert" && !s.reservedBy && (includeMine || s.auteurId !== me) && !isPast(s);
    }).sort(function (a, b) { return slotStart(a) - slotStart(b); });
  }
  function isMine(sl) { return !!(cache.me && sl && sl.auteurId === cache.me.id); }
  function createSlot(data) {
    return api("POST", "slots", {
      type: data.type, matiere: data.matiere, annee: data.annee, date: data.date,
      debut: data.debut, fin: data.fin, lieu: data.lieu, details: data.details
    }).then(afterWrite);
  }
  function reserveSlot(id) {
    return api("POST", "slots/" + encodeURIComponent(id) + "/reserve").then(afterWrite).then(function (r) {
      if (r.ok) r.slot = getSlot(id) || r.slot;
      return r;
    });
  }
  function cancelSlot(id) { return api("POST", "slots/" + encodeURIComponent(id) + "/cancel").then(afterWrite); }
  function completeSlot(id, me, rating, feedback) {
    return api("POST", "slots/" + encodeURIComponent(id) + "/complete", { rating: rating || null, feedback: feedback || "" }).then(afterWrite);
  }
  function mySlots(me) {
    return cache.slots.filter(function (s) { return s.auteurId === me || s.reservedBy === me; });
  }
  function statsFor(me) {
    var done = cache.slots.filter(function (s) { return s.statut === "termine"; });
    var given = done.filter(function (s) { return helperOf(s) === me; });
    var received = done.filter(function (s) { return learnerOf(s) === me; });
    var rated = given.filter(function (s) { return s.rating; });
    var avg = rated.length ? rated.reduce(function (a, s) { return a + s.rating; }, 0) / rated.length : null;
    return { given: given.length, received: received.length, avg: avg };
  }

  /* ---------- Messagerie ---------- */
  // Renvoie une Promise avec l'identifiant de la conversation
  function getOrCreateConversation(me, other) {
    return api("POST", "conversations", { otherUserId: Number(other) }).then(afterWrite).then(function (r) {
      if (!r.ok) throw new Error(r.error);
      return S(r.id);
    });
  }
  function conversationsFor(me) {
    return cache.conversations.filter(function (c) { return c.participants.indexOf(me) > -1; })
      .sort(function (a, b) { return lastAt(b) - lastAt(a); });
  }
  function lastAt(c) { var m = c.messages[c.messages.length - 1]; return m ? new Date(m.at).getTime() : 0; }
  function unreadIn(c, me) {
    var lr = c.lastRead && c.lastRead[me] ? new Date(c.lastRead[me]).getTime() : 0;
    return c.messages.filter(function (m) { return m.from !== me && m.from !== "system" && new Date(m.at).getTime() > lr; }).length;
  }
  function unreadTotal(me) { return conversationsFor(me).reduce(function (n, c) { return n + unreadIn(c, me); }, 0); }
  function markConvRead(id, me) {
    var c = cache.conversations.find(function (x) { return x.id === S(id); });
    if (c && me && unreadIn(c, me) === 0) return Promise.resolve({ ok: true });
    if (c && me) c.lastRead[me] = new Date().toISOString(); // mise à jour immédiate de l'affichage
    return api("POST", "conversations/" + encodeURIComponent(id) + "/read");
  }
  function sendMessage(convId, from, text) {
    return api("POST", "conversations/" + encodeURIComponent(convId) + "/messages", { text: text }).then(afterWrite);
  }

  /* ---------- Notifications ---------- */
  function notificationsFor(me) {
    return cache.notifications.filter(function (n) { return n.userId === me; })
      .sort(function (a, b) { return new Date(b.at) - new Date(a.at); });
  }
  function markNotifsRead(me) {
    cache.notifications.forEach(function (n) { n.read = true; });
    return api("POST", "notifications/read-all");
  }
  function markNotifRead(id) {
    cache.notifications.forEach(function (n) { if (n.id === S(id)) n.read = true; });
    return api("POST", "notifications/" + encodeURIComponent(id) + "/read");
  }

  /* ---------- Divers ---------- */
  function resetDemo() { return api("POST", "demo/reset"); }
  function load() { return cache; }
  function esc(s) {
    return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }
  /** Texte en minuscules et sans accents : « Hélia » et « helia » donnent la même chose. */
  function norm(t) {
    t = String(t == null ? "" : t).toLowerCase();
    return t.normalize ? t.normalize("NFD").replace(/[\u0300-\u036f]/g, "") : t;
  }
  function param(name) { return new URLSearchParams(location.search).get(name); }

  window.SL = {
    MATIERES: MATIERES, LIEUX: LIEUX, ANNEES: ANNEES,
    onReady: onReady, refresh: refresh, poll: poll, load: load, resetDemo: resetDemo,
    getUser: getUser, currentUser: currentUser, fullName: fullName, shortName: shortName, initials: initials, studentLabel: studentLabel,
    login: login, register: register, logout: logout, requireAuth: requireAuth, updateUser: updateUser, changePassword: changePassword,
    fmtShort: fmtShort, fmtLong: fmtLong, dayNum: dayNum, monthShort: monthShort, relTime: relTime, clock: clock,
    isPast: isPast, hasStarted: hasStarted, slotStart: slotStart, todayISO: function () { return iso(today()); }, addDays: addDays, parseISO: parseISO,
    getSlot: getSlot, helperOf: helperOf, learnerOf: learnerOf, otherOf: otherOf,
    availableSlots: availableSlots, createSlot: createSlot, reserveSlot: reserveSlot, cancelSlot: cancelSlot, completeSlot: completeSlot,
    mySlots: mySlots, statsFor: statsFor,
    getOrCreateConversation: getOrCreateConversation, conversationsFor: conversationsFor, unreadIn: unreadIn, unreadTotal: unreadTotal,
    markConvRead: markConvRead, sendMessage: sendMessage,
    notificationsFor: notificationsFor, markNotifsRead: markNotifsRead, markNotifRead: markNotifRead,
    esc: esc, norm: norm, param: param, isMine: isMine, deleteAccount: deleteAccount
  };
})();
