# SocialMediaWeb

For a detailed walkthrough of the entire application, read the [complete project architecture guide](docs/COMPLETE_PROJECT_ARCHITECTURE.md). It covers startup, every feature area, data flows, database models, API routes, security, background jobs, AI, local development, and Azure deployment.

SocialMediaWeb is a full-stack social media web application built with an ASP.NET Core Web API backend and a React frontend. It supports user authentication, social posts, comments, likes, friend requests, profile management, and an admin dashboard.

## Features

- User registration and login
- JWT-based authentication and authorization
- User profiles and profile media
- Social media posts with image/file upload support
- Comments and likes
- Friend request management
- Admin dashboard with pages for dashboard, settings, tables, maps, and calendar
- Swagger UI for API testing in development
- SQL Server database integration with Entity Framework Core
- Asynchronous direct chat backed by Aspire-managed Azure Service Bus
- Agent-assisted post creation and repurposing in AI Studio (plan, draft, review, refine)

## Tech Stack

### Backend

- ASP.NET Core Web API
- .NET 10.0
- Entity Framework Core
- SQL Server
- JWT Bearer Authentication
- Swagger / Swashbuckle
- BCrypt password hashing

### Frontend

- React 18
- React Router
- Axios
- Bootstrap / React Bootstrap
- Material UI
- Tailwind CSS
- Chart.js

## Project Structure

```text
SocialMediaWeb/
+-- Backend/
|   +-- Controllers/
|   +-- Dtos/
|   +-- Migrations/
|   +-- Models/
|   +-- Services/
|   +-- wwwroot/
|   +-- Program.cs
|   +-- SocialMediaWeb.csproj
|   +-- appsettings.json
+-- Frontend/
|   +-- public/
|   +-- src/
|   +-- package.json
|   +-- tailwind.config.js
+-- README.md
```

## Prerequisites

Install the following before running the project:

- .NET SDK compatible with the backend target framework
- SQL Server or SQL Server Express
- Node.js and npm
- Visual Studio, Visual Studio Code, or another preferred editor

## Backend Setup

1. Open the backend folder:

   ```bash
   cd Backend
   ```

2. Update the SQL Server connection string in `appsettings.json`:

   ```json
   "ConnectionStrings": {
     "Con": "Data Source=YOUR_SERVER;Initial Catalog=SocialMedia;Integrated Security=True;Encrypt=false;"
   }
   ```

3. Restore backend dependencies:

   ```bash
   dotnet restore
   ```

4. Apply Entity Framework migrations:

   ```bash
   dotnet ef database update
   ```

5. Run the API:

   ```bash
   dotnet run
   ```

6. In development, open Swagger UI from the URL shown in the terminal, usually:

   ```text
   https://localhost:5001/swagger
   ```

## Frontend Setup

1. Open the frontend folder:

   ```bash
   cd Frontend
   ```

2. Install dependencies:

   ```bash
   npm install
   ```

3. Start the React app:

   ```bash
   npm start
   ```

4. Open the app in the browser:

   ```text
   http://localhost:3000
   ```

## Docker Setup

The root `Dockerfile` builds the application image and a separate Nginx edge image. Nginx serves compiled React assets, terminates HTTPS and proxies pages/API requests to private Kestrel. SQL Server remains a separate infrastructure dependency. Optional writing assistants run inside the .NET API using Microsoft Agent Framework. See [the Nginx setup](docs/NGINX.md) for routing, limits and checks.

1. Create a local environment file:

   ```bash
   cp .env.example .env
   ```

2. Update `.env` with a strong SQL Server password and production-safe JWT secret.

3. Build and start the core stack:

   ```bash
   # First prepare TLS in PowerShell: ./scripts/Initialize-LocalHttps.ps1 -Trust
   docker compose up --build
   ```

4. Open the combined application:

   ```text
   https://localhost:8443
   ```

   Nginx serves the public HTTPS endpoint. The Compose API runs privately in Production with Swagger disabled; HTTP port 8080 redirects to HTTPS.

5. If this is a fresh database, apply Entity Framework migrations against the SQL Server container before using the app:

   ```bash
   dotnet ef database update --project Backend/SocialMediaWeb.csproj --connection "Server=localhost,1433;Database=SocialMedia;User Id=sa;Password=Change_this_password_123!;TrustServerCertificate=True;Encrypt=False;"
   ```

6. To enable writing assistants, set `GENAI_API_KEY` and `GENAI_MODEL` in `.env`,
   then recreate the app with `docker compose up -d --build app`. `GENAI_BASE_URL`
   defaults to NVIDIA NIM. No separate GenAI service is needed.

## Docker Hub image

The published combined application image is `ramp1712/socialmediaweb:latest`.

```bash
docker pull ramp1712/socialmediaweb:latest
docker compose up
```

For the complete build, validation, replacement, and publishing procedure, see the Docker deployment guide in `docs`.

## Available Frontend Scripts

Run these commands inside the `Frontend` folder:

```bash
npm start
npm run build
npm test
```

## Environment Configuration

The backend uses the following important configuration sections in `appsettings.json`:

- `ConnectionStrings:Con` for the SQL Server database connection
- `JWT:ValidAudience` for the allowed JWT audience
- `JWT:ValidIssuer` for the token issuer
- `JWT:Secret` for signing JWT tokens
- `JWT:TokenValidityInMinutes` for access token lifetime
- `JWT:RefreshTokenValidityInDays` for refresh token lifetime

For production, move sensitive values such as database credentials and JWT secrets to environment variables, user secrets, or a secure secret manager.

## API Notes

- Swagger is enabled in development mode.
- Static files are served from `Backend/wwwroot`.
- Uploaded images are stored under `wwwroot/Images`.
- Uploaded post files are stored under `wwwroot/posts`.
- CORS is configured to allow the React frontend to call the API.

### Durable chat delivery

The Aspire AppHost creates a `chat-messages` Service Bus queue and launches a .NET
isolated Durable Functions project to process it. `POST /api/chat` accepts an
authenticated sender's message and returns `202 Accepted`; the durable orchestration
retries SQL persistence and the unique message id prevents duplicate delivery. A stable
client-generated `clientMessageId` is supported for retry deduplication. Conversation
endpoints are authenticated and use the user id in the JWT:

- `POST /api/chat` with `{ "receiverId": 42, "content": "Hi", "clientMessageId": "<optional-guid>" }`
- `GET /api/chat/with/42?limit=50`
- `PUT /api/chat/with/42/read`

Apply the `AddChatMessages` EF migration before using chat against an existing database.
The React UI is available at `/chat`. See [the durable chat implementation guide](docs/DURABLE_CHAT_ARCHITECTURE.md)
for the full Azure Storage, Functions, Service Bus, Aspire, Docker, and code-path design.

## GenAI Integration Notes

AI Studio includes post creation and repurposing workflows. Microsoft Agent
Framework coordinates Planner, Writer, Reviewer and Editor agents. Review and edit
the result, then open it in the existing post composer to share. The existing
`POST /api/GenAi/generate-text` contract remains available.

See [Agent workflows](docs/AGENT_WORKFLOWS.md) for configuration, API contracts,
limits and reproducible tests. ComfyUI image generation remains independent.

Explore also includes **Ask your feed**, using Chroma retrieval, Microsoft Agent
Framework grounded answers and Redis caching. See [RAG and caching](docs/RAG_AND_CACHING.md)
for setup, cache invalidation, API contracts and checks.

## Build

Build the backend:

```bash
cd Backend
dotnet build
```

Build the frontend:

```bash
cd Frontend
npm run build
```

## Security Notes

The local Docker app now runs at **https://localhost:8443**; HTTP port 8080 redirects
to HTTPS. Prepare the local certificate/private signing key with
`./scripts/Initialize-LocalHttps.ps1 -Trust` before the first build on a new machine.
See [the security audit and regression checks](docs/SECURITY_AUDIT.md).

## Privacy and compliance

Public policy pages live at `/legal/privacy`, `/legal/terms`, `/legal/refunds`, `/legal/cookies`, `/legal/business` and `/legal/accessibility`. Account export and deletion are under Settings → Privacy & data. Set the operator details (`PRIVACY_*`, `GUARDIAN_*`) in `.env` before any public launch; the pages show a visible warning while they are blank.

- [20-point compliance checklist and launch review](docs/COMPLIANCE_CHECKLIST.md)
- [Privacy API contract](docs/PRIVACY_API.md)
- [Third-party providers and visual asset licences](docs/THIRD_PARTY_AND_ASSETS.md)
- [Brand, copyright and trademark review](docs/BRAND_AND_IP_REVIEW.md)

## Safety and moderation

Accounts can be public or private (private: posts, stories and connections visible to friends only). Members can block each other; messages from non-friends arrive as message requests. Members report posts, comments, messages and accounts, and administrators review them at `/reports`, view any account at `/users`, remove content and suspend accounts, with every action audited. See [Safety and moderation](docs/SAFETY_AND_MODERATION.md) and [UI design](docs/UI_DESIGN.md).

## Azure deployment

Pull requests run tests through GitHub Actions. Pushes to `master` build both .NET images, push them to Azure Container Registry and deploy them to Azure Container Apps using `infra/azure/main.bicep`.

- [ACR and GitHub Actions setup](docs/AZURE_CICD.md)
- [System design review and launch gaps](docs/SYSTEM_DESIGN_REVIEW.md)
- [Azure and Docker architecture](docs/AZURE_AND_DOCKER_ARCHITECTURE.md)

- Do not commit production database credentials.
- Do not use development JWT secrets in production.
- Use HTTPS in deployed environments.
- Review CORS settings before deploying publicly.

## License

This project is available for educational and development use. Add a license file before publishing it as an open-source repository.
