# Ticket Manager

Version Angular et .NET du gestionnaire de tickets. Ce dossier est autonome et ne contient pas l’ancienne application React/Node.

## Stack

- Angular 21, TypeScript et SCSS
- ASP.NET Core / C# sur .NET 10
- PostgreSQL 17
- Authentification JWT et mots de passe hachés avec bcrypt
- Tri IA des tickets via un endpoint OpenAI-compatible
- Notifications dans l’application pour les tickets critiques fiables

Le backend est séparé en Domain, Application, Infrastructure et Api. Il réutilise le schéma PostgreSQL du projet d’origine, fourni ici dans `backend/`, puis ajoute les migrations de tri IA et de notifications.

## Démarrage avec Docker

Prérequis : Docker Engine et Docker Compose. Copier puis configurer le fichier d’environnement :

```sh
cp backend/.env.example backend/.env
```

Définir un mot de passe PostgreSQL et un secret JWT aléatoire d’au moins 32 octets dans `backend/.env`. Un secret peut être généré avec `openssl rand -hex 32`. Pour activer le tri IA avec Gemini, renseigner `LLM_API_KEY`; le modèle par défaut est `gemini-flash-lite-latest` et l’URL OpenAI-compatible est configurable dans `LLM_BASE_URL`. Sans clé, les tickets sont créés avec l’état `unavailable`, sans bloquer le workflow. Puis lancer depuis ce dossier :

```sh
docker compose --env-file backend/.env up --build -d
```

Pour suivre leurs logs ensuite :
```sh
docker compose --env-file backend/.env logs -f
```

Pour arrêter les services :
```sh
docker compose --env-file backend/.env down
```

Pour lancer uniquement l'API :
```sh
docker compose --env-file backend/.env up -d --force-recreate api
```


- Application Angular : http://localhost:4200
- API .NET : http://localhost:5077
- PostgreSQL : 127.0.0.1:5433

Les trois ports sont liés à `127.0.0.1`. La base utilise le volume `postgres_data_dotnet`, séparé de celui de l’ancien projet. Les scripts SQL s’exécutent uniquement lors de la première création du volume. Pour une base existante, appliquer les migrations manquantes dans l'ordre : `phase9-ticket-triage.sql`, `phase10-ticket-notifications.sql`, `phase11-deleted-tickets.sql`, `phase12-deleted-user-history.sql`, `phase13-ticket-history.sql`, `phase14-dev-role-screenshots.sql`, puis `phase15-edit-screenshots.sql`.

Si les migrations 9 et 10 sont déjà appliquées, exécuter depuis la racine du projet :

```sh
docker compose --env-file backend/.env up -d db
docker compose --env-file backend/.env exec -T db \
  psql -v ON_ERROR_STOP=1 -U ticket_manager_app -d ticket_manager \
  < backend/phase11-deleted-tickets.sql
docker compose --env-file backend/.env exec -T db \
  psql -v ON_ERROR_STOP=1 -U ticket_manager_app -d ticket_manager \
  < backend/phase12-deleted-user-history.sql
docker compose --env-file backend/.env exec -T db \
  psql -v ON_ERROR_STOP=1 -U ticket_manager_app -d ticket_manager \
  < backend/phase13-ticket-history.sql
docker compose --env-file backend/.env exec -T db \
  psql -v ON_ERROR_STOP=1 -U ticket_manager_app -d ticket_manager \
  < backend/phase14-dev-role-screenshots.sql
docker compose --env-file backend/.env exec -T db \
  psql -v ON_ERROR_STOP=1 -U ticket_manager_app -d ticket_manager \
  < backend/phase15-edit-screenshots.sql
docker compose --env-file backend/.env up -d --build
```

Adapter l'utilisateur et le nom de la base si nécessaire. Les tickets supprimés avant cette migration ne peuvent pas être récupérés par celle-ci.

### Consulter la base de données

Depuis la racine du projet, connecte-toi à PostgreSQL avec le conteneur `db` démarré :

```sh
docker compose --env-file backend/.env exec db psql -U ticket_manager_app -d ticket_manager
```

Adapte l'utilisateur et le nom de la base si tu as modifié les valeurs par défaut dans `backend/.env`.

Dans `psql`, affiche les tables :

```text
\dt
```

Pour consulter les dix premiers tickets :

```sql
SELECT id, title, status, priority, user_id
FROM tickets
ORDER BY id
LIMIT 10;
```

Pour afficher les résultats verticalement, active ou désactive le mode étendu avec `\x`. Si `--More--` apparaît, appuie sur `q` pour revenir à l'invite.

Pour quitter `psql` :

```text
\q
```

### Comptes et rôles

À l'inscription, le mot de passe doit contenir au moins 8 caractères, dont une majuscule et un chiffre. Cette règle ne bloque pas la connexion des comptes existants.

Crée un compte dans l’application pour pouvoir enregistrer et modifier des tickets. Pour le promouvoir administrateur, lance la commande depuis la racine de `Ticket_Manager_Angular_DotNet` :

```sh
docker compose --env-file backend/.env exec db \
  psql -U ticket_manager_app -d ticket_manager \
  -c "UPDATE users SET role = 'admin' WHERE email = 'email-adresse@example.com';"
```

Trois rôles existent : `user`, `dev` et `admin`. Un administrateur peut changer le rôle d'un autre compte depuis « Administration » (ou via `UPDATE users SET role = 'dev' WHERE email = '...';`).

- **Utilisateur** : crée des tickets (avec une capture d'écran facultative) et peut modifier le titre, la description et la priorité de ses propres tickets à traiter ou les supprimer. Il ne peut ni assigner un ticket ni changer son statut.
- **Développeur** : en plus, il peut changer le statut, assigner et modifier la priorité de tout ticket non fermé. Le bouton « Démarrer » lui assigne automatiquement le ticket, même s'il était déjà assigné ; l'assignation reste modifiable ensuite. Il ne peut pas modifier un ticket fermé, supprimer le ticket d'un autre, ni accéder à l'administration, à l'historique ou aux tickets supprimés.
- **Administrateur** : tous les droits. Seuls les développeurs et administrateurs peuvent recevoir une assignation.

Une capture d'écran (PNG, JPEG, GIF ou WebP, 2 Mo maximum) peut être jointe à la création d'un ticket ; elle est affichée dans le détail du ticket. Elle peut aussi être ajoutée, remplacée ou retirée lors de la modification : par le créateur sur ses tickets non fermés, par un développeur sur tout ticket non fermé et par un administrateur.

Le rôle du jeton est comparé au rôle actuel en base lors de chaque requête authentifiée. Après un changement de rôle, l'utilisateur doit se déconnecter et se reconnecter ; un jeton dont le rôle ne correspond plus est refusé. Cette vérification n'est pas une révocation permanente : si le rôle initial est rétabli avant l'expiration du jeton, celui-ci peut redevenir utilisable.

## Développement local

Prérequis : .NET SDK 10, Node.js 22, npm 11 et PostgreSQL configuré avec les scripts `backend/*.sql`.

```sh
export PGHOST=localhost PGPORT=5432 PGDATABASE=ticket_manager PGUSER=ticket_manager_app
export PGPASSWORD='<mot-de-passe-postgresql>' JWT_SECRET="$(openssl rand -hex 32)"
dotnet run --project backend-dotnet/src/TicketManager.Api
```

Dans un second terminal :

```sh
cd frontend-angular
npm ci
npm start -- --port 4200
```

Le front local appelle l’API sur `http://localhost:5077`, configurée dans `frontend-angular/src/app/core/api.config.ts`.

La confiance est une estimation de l'IA sur la mesure dans laquelle le titre et la description justifient sa classification (priorité, urgence et catégorie), pas une probabilité mesurée. Une notification est créée seulement si le fournisseur classe le ticket `critical` avec une confiance d’au moins `0.85` : une demande critique trop vague peut donc ne pas déclencher d'alerte. À la création, elle est adressée aux administrateurs et à la personne assignée. À chaque nouvelle assignation, la notification de la personne assignée apparaît comme non lue, y compris si elle s'assigne elle-même le ticket. Elle disparaît de sa liste lorsqu'elle est désassignée, mais reste en base ; les administrateurs conservent leurs alertes générales. Un changement sans nouvelle assignation ne réactive pas la notification. La liste est actualisée toutes les 10 secondes pendant la session.

La fermeture d'un ticket nécessite une confirmation : seul un administrateur peut ensuite le modifier, le remettre en traitement ou le supprimer. Le créateur peut supprimer son propre ticket tant qu'il n'est pas fermé.

L'historique des tickets, y compris supprimés, est visible uniquement des administrateurs. Il enregistre les créations et modifications à partir de la migration 13, avec l'acteur, la date et les valeurs avant/après ; les changements automatiques sont également enregistrés. L'affichage masque les champs passant de null à null, l'identifiant du créateur et l'état technique du tri, sans supprimer ces données en base. Les actions antérieures ne sont pas reconstituées. Cet historique peut contenir le texte des tickets et des données personnelles, y compris après suppression d'un compte : définir une politique de conservation avant mise en production.

La suppression d'un ticket est logique : il disparaît de la file active mais reste consultable en lecture seule dans « Tickets supprimés », réservé aux administrateurs, avec la date et l'auteur de la suppression. Les notifications restent en base et celles des administrateurs et de la personne encore assignée indiquent que le ticket a été supprimé. La conservation de ces données doit être adaptée aux exigences de confidentialité et de durée de conservation avant mise en production.

Un administrateur peut supprimer un autre compte depuis « Administration » après confirmation. Le compte est supprimé définitivement et ses notifications personnelles sont supprimées. Son nom est remplacé par un identifiant (`Utilisateur supprimé #id`) sur les tickets et dans l'historique, ce qui évite toute confusion avec un nouveau compte portant le même nom ; les tickets à traiter ou en cours affectés à ce compte deviennent non assignés. Le compte `triage-check` ne peut pas recevoir de nouvelle assignation ; les assignations préexistantes ne sont pas modifiées automatiquement. Les noms conservés pour l'historique restent des données personnelles et nécessitent une politique de conservation adaptée.

## Vérifications

```sh
dotnet test backend-dotnet/TicketManager.sln
cd frontend-angular
npm run lint
npm run typecheck
npm test -- --watch=false
npm run build
```

Le workflow GitHub Actions `.github/workflows/ci.yml` exécute le lint, la vérification TypeScript, les tests et les builds sur chaque push et pull request. Il vérifie aussi les dépendances npm et NuGet et échoue en présence de vulnérabilités de sévérité élevée ou critique.

## Git

Ce dossier contient son propre dépôt Git, indépendant du dépôt `Ticket_Manager` d’origine.
