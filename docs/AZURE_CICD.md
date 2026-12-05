# Azure deployment with ACR and GitHub Actions

Everything deployed is .NET: the ASP.NET Core API (serving the built React app) and the Azure Functions worker, both as Azure Container Apps pulling from Azure Container Registry (ACR). ComfyUI is not deployed.

| File | Purpose |
|---|---|
| `.github/workflows/ci.yml` | On every pull request: .NET tests, frontend tests and build, Bicep compile. |
| `.github/workflows/deploy.yml` | On push to `master` (or manual run): runs CI, provisions Azure, builds and pushes both images to ACR, rolls out the new revision, smoke-tests it. |
| `infra/azure/main.bicep` | Every Azure resource: ACR, Container Apps environment in its own VNet, API and Functions apps, Azure SQL, Service Bus with the five queues, Storage, Log Analytics, and a managed identity with `AcrPull`. |

```
push to master ─► CI (tests) ─► Bicep pass 1 (infra, ACR) ─► docker build+push to ACR (tag = commit SHA)
                                                         └─► Bicep pass 2 (container apps use the new tag) ─► smoke test
```

Images are tagged with the commit SHA, so every revision traces back to a commit. To roll back, re-run the deploy workflow for an older commit, or use **Revisions** in the Container App.

## One-time setup

You need the Azure CLI and Owner rights on the subscription for these steps. Replace the placeholders.

### 1. Resource group and providers

```bash
az login
az account set --subscription <SUBSCRIPTION_ID>
az group create --name rg-socialbutterfly --location centralindia
for ns in Microsoft.App Microsoft.ContainerRegistry Microsoft.OperationalInsights Microsoft.ServiceBus \
          Microsoft.Sql Microsoft.Storage Microsoft.Network Microsoft.ManagedIdentity Microsoft.Cache Microsoft.KeyVault; do
  az provider register --namespace $ns
done
```

### 2. Let GitHub sign in to Azure without a password (OIDC)

```bash
APP_ID=$(az ad app create --display-name socialbutterfly-github --query appId -o tsv)
az ad sp create --id $APP_ID
az ad app federated-credential create --id $APP_ID --parameters '{
  "name": "github-production",
  "issuer": "https://token.actions.githubusercontent.com",
  "subject": "repo:<GITHUB_OWNER>/<REPO>:environment:production",
  "audiences": ["api://AzureADTokenExchange"]
}'
RG_ID=$(az group show --name rg-socialbutterfly --query id -o tsv)
az role assignment create --assignee $APP_ID --role Contributor --scope $RG_ID
# Needed so the template can grant the apps' identity AcrPull on the registry:
az role assignment create --assignee $APP_ID --role "Role Based Access Control Administrator" --scope $RG_ID
```

Both roles are scoped to the one resource group. `Contributor` also allows pushing images to the registry.

### 3. GitHub environment, variables and secrets

In the repository, open **Settings → Environments → New environment** and name it `production`. Optionally add yourself as a required reviewer so each deployment waits for approval. Add these to that environment.

**Variables**

| Name | Value |
|---|---|
| `AZURE_CLIENT_ID` | `$APP_ID` from step 2 |
| `AZURE_TENANT_ID` | `az account show --query tenantId -o tsv` |
| `AZURE_SUBSCRIPTION_ID` | your subscription ID |
| `AZURE_RESOURCE_GROUP` | `rg-socialbutterfly` |
| `AZURE_NAME_PREFIX` | optional, default `sbfly` (3–11 lowercase letters/digits) |
| `ADMIN_EMAIL` | first administrator's email |
| `SMTP_HOST`, `SMTP_USERNAME`, `SMTP_FROM_ADDRESS`, `SMTP_PORT` | e.g. Azure Communication Services Email: `smtp.azurecomm.net`, `587` |
| `GENAI_MODEL` | optional NVIDIA model ID for writing assistants |
| `PRIVACY_BUSINESS_NAME`, `PRIVACY_BUSINESS_ADDRESS`, `PRIVACY_SUPPORT_EMAIL`, `PRIVACY_EMAIL`, `PRIVACY_GRIEVANCE_OFFICER` | operator details shown on `/legal/business` (see [compliance checklist](COMPLIANCE_CHECKLIST.md)) |
| `CUSTOM_HOSTNAME` | leave empty at first (see *Custom domain*) |

**Secrets**

| Name | Notes |
|---|---|
| `AZURE_SQL_ADMIN_PASSWORD` | 12+ chars with upper, lower, digit and symbol |
| `JWT_SECRET` | at least 32 random chars: `openssl rand -base64 48` |
| `ADMIN_PASSWORD` | first administrator's password |
| `NVIDIA_API_KEY` | optional; enables AI writing, images and Ask feed embeddings |
| `SMTP_PASSWORD` | optional; required for real verification emails |
| `GIPHY_API_KEY` | optional |
| `MFA_KEY` | recommended; 32+ random chars. Encrypts authenticator-app secrets. If unset it's derived from `JWT_SECRET` |
| `GOOGLE_CLIENT_SECRET`, `GITHUB_OAUTH_CLIENT_SECRET`, `FACEBOOK_APP_SECRET`, `APPLE_PRIVATE_KEY` | optional social sign-in; see [SOCIAL_LOGIN.md](SOCIAL_LOGIN.md) |

**Variables for social sign-in** (optional; a provider is enabled only when its id *and* secret are set): `GOOGLE_CLIENT_ID`, `GITHUB_OAUTH_CLIENT_ID`, `FACEBOOK_APP_ID`, `APPLE_CLIENT_ID`, `APPLE_TEAM_ID`, `APPLE_KEY_ID`. GitHub reserves the `GITHUB_` prefix, hence `GITHUB_OAUTH_*`.

### 4. First deployment

Push to `master`, or run **Actions → Deploy to Azure → Run workflow**. The first run takes about 15–25 minutes because Azure SQL and the Container Apps environment are created. The summary shows the app URL, `https://sbfly-api.<random>.<region>.azurecontainerapps.io`. Database migrations run on API startup, and the admin account is seeded from `ADMIN_EMAIL`/`ADMIN_PASSWORD`.

## How it's configured

* **Secrets** come from GitHub encrypted secrets and are written to **Azure Key Vault** (RBAC mode, soft delete and purge protection on). The Container Apps only hold Key Vault references, read with the apps' managed identity, which has the read-only *Key Vault Secrets User* role. Connection strings for SQL, Service Bus, Storage and Redis are generated by the template, stored in Key Vault, and never leave Azure. To rotate a secret, add a new version in Key Vault: the apps pick it up within about 30 minutes, or immediately on a new revision. The parameters file only exists on the runner during the job.
* **Purge protection cannot be turned off.** A deleted vault keeps its name reserved for 90 days, so tearing down and redeploying the same resource group within that window needs `az keyvault recover` (or a different `namePrefix`).
* **Proxy trust:** the environment lives in subnet `10.10.0.0/23`, and the API trusts forwarded headers only from that range (`Security__TrustedNetworks__0`). Per-IP rate limits therefore see real client addresses.
* **Media:** storage has anonymous access disabled. Media is streamed through `/api/PublicMedia`.
* **Replicas:** API `1..apiMaxReplicas` (default 1), Functions fixed at 1. See [system design review](SYSTEM_DESIGN_REVIEW.md) before raising the API maximum.
* **Logs:** container stdout/stderr go to the `sbfly-logs` Log Analytics workspace (`ContainerAppConsoleLogs_CL`).
* **Not deployed:** Redis and Chroma. AI caching then becomes a no-op and Ask feed reports *unavailable*. Everything else works.

## Indian production operations

Set all five public operator variables listed above in the production environment. The grievance email must reach an accountable officer and a backup outside office hours. The alert sends intake notifications there. Check the queue directly during any monitoring outage. Complaints by email and official orders also need a case number, receipt time, owner, deadline, decision and reply time. Use a synthetic report to verify actual delivery and record elapsed time before launch.

Acknowledge complaints within 24 hours. Resolve ordinary grievances within seven days and specified removal complaints within 36 hours. Route qualifying intimate imagery and impersonation complaints for removal within two hours. Handle qualifying official orders or notices within three hours. The queue uses two hours for nudity and impersonation and a conservative 36 hours for other in-app reports.

The workspace retains logs for 180 days in an Indian region. Verify current ingestion and table-level retention for API, worker, database, cache, vault, registry, messaging and storage. Enable subscription Activity Log export to this workspace with the subscription owner. Inventory external services separately. Restrict log access, check timestamps against the approved NTP source, and test retrieval using a known event. Nominate and communicate the CERT-In point of contact. For a reportable incident, record when it came to notice and report available facts to CERT-In within six hours. Preserve the submission and supplement it as facts arrive.

The database stores registration details separately on closure and captures removed content records. Restrict direct SQL and storage access to authorised operators. For a preservation order, identify the covered records and media immediately, suspend SQL expiry by setting their RetainedRecords.ExpiresAt to NULL, and preserve protected copies of the relevant blobs before soft-delete expiry. Record the authority, scope, release date and person responsible. Azure blob soft delete applies to all deleted blobs in the account for 180 days. Storage and log retention incur charges.

[Official CERT-In directions](https://cert-in.org.in/PDF/CERT-In_Directions_70B_28.04.2022.pdf) · [MeitY intermediary guidance](https://www.meity.gov.in/static/uploads/2026/02/49d4c4b42fc2d3dce00e0fdcf7ed1389.pdf)

## Custom domain

The template doesn't manage domain bindings yet. **Redeploying it would remove a binding added in the portal.** Before using a custom domain, add `customDomains` with a managed certificate to the API app's `ingress` in `main.bicep`, then set `CUSTOM_HOSTNAME` so JWT issuer/audience and allowed origins match.

## Costs to expect

Running continuously: Container Apps (two always-on 0.5 vCPU replicas), Azure SQL S0, Service Bus Standard, ACR Basic, storage and Log Analytics ingestion. Check the Azure pricing calculator for your region. To stop compute, scale both apps to 0. Deleting the resource group removes everything, including the database.
