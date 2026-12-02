# Set up your own DayDropCal instance

Create a private calendar for your family using your own Azure account. You do not need to install Docker, write code, or run dozens of terminal commands. An Azure deployment form does the infrastructure work for you. No terminal is required.

## Before you start

- An [Azure subscription](https://azure.microsoft.com/free/) with permission to create resources and assign roles (for example, Owner). Azure charges for hosting and storage; DayDropCal itself is free.
- The email address you'll use to sign in as the calendar administrator.
- A [Resend](https://resend.com/) account and a domain you control for sending email. A custom website address is optional.

## 1. Configure sending email

In the Resend dashboard:

1. Under **Domains**, add a sending domain, such as `notify.example.com`.
2. Copy the DNS records Resend shows into your DNS provider's dashboard, then click Verify in Resend. Wait until the domain is verified.
3. Under **API Keys**, create a key with **Sending access** for your verified domain. Keep it private. The installer will ask you for it without displaying it.
4. Choose a From address (for example, `calendar@notify.example.com`) and a sender display name (for example, Family Countdown). You do not need to set up incoming mail.

[Resend domain instructions](https://resend.com/docs/dashboard/domains/introduction)

## 2. Deploy your calendar to Azure

**[Deploy to Azure — open the setup form](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fharder-labs%2Fdaydropcal%2Fmain%2Finfra%2Fazuredeploy.json)**

Azure opens a deployment form in your own account. No code or terminal commands are necessary.

1. Select your subscription and create a **new resource group** (for example, `daydropcal-family`). Choose a hosting region.
2. Leave the generated app name, location, image, registry, public origin, and existing environment settings at their defaults. Set the calendar year, your administrator email, and sender. For the sender, use the format `Family Countdown <calendar@notify.example.com>`.
3. Enter your Resend sending-only key in the secure API key field. Click **Review + create**, then **Create**. Review the Azure costs before confirming.
4. When deployment finishes, open **Outputs** and copy the `adminUrl` and `calendarUrl`. Azure may take another minute or two to start the app.

The template uses a reviewed, prebuilt DayDropCal release, secure Blob Storage, managed identity, and one small Container App. No container registry or separate database is needed.

If Azure reports an environment quota limit, use the guided installer below. It can select an existing Container Apps environment while keeping the new app and storage separate.

### Alternative: Run the guided Azure installer

Open [Azure Cloud Shell](https://shell.azure.com/) in your browser, select **Bash**, and sign in. Choose an ephemeral session if Azure offers one. The required Azure tools are already installed.

Paste this one command:

```sh
git clone https://github.com/harder-labs/daydropcal.git && cd daydropcal && bash scripts/setup-azure.sh
```

Answer the prompts for your subscription, region, calendar year, administrator email and verified sender. Review the resources and confirm creation, then enter your sending-only Resend key at the hidden prompt. The installer creates a separate Azure resource group, private storage, managed identity, and a secure Container App. It uses a versioned prebuilt image when publicly available, or builds the application in Azure if necessary (the latter adds a Basic Container Registry and its costs). There is no local Docker installation.

For either deployment method, allow several minutes for Azure to provision the resources. A single small warm replica keeps the private calendar and its reminder service running. Use the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/) and set a budget alert in Cost Management. The installer does not create or send any recipient emails.

If the installation stops, inspect the new resource group in the Azure portal before retrying. The installer will never delete or modify an existing instance.

## 3. Sign in and create your calendar

Use the administrator and calendar URLs from the Azure deployment outputs or guided installer. Open the admin link, enter your administrator email, and follow the magic link in your inbox. You can now [create your first calendar](/create-calendar). No separate admin hostname is necessary.

## Optional: Use your own website address

The generated Azure HTTPS address works immediately. If you prefer a subdomain such as `calendar.example.com`, open Azure Cloud Shell in Bash, clone the repository if you have not already done so, and run:

```sh
git clone https://github.com/harder-labs/daydropcal.git && cd daydropcal && bash scripts/configure-domain.sh
```

If you already cloned the repository, run just `bash scripts/configure-domain.sh` from that directory. It asks for your new resource group and app, prints the two DNS records to add at your registrar, then binds an Azure-managed HTTPS certificate after you confirm DNS is ready. Your sign-in URL changes to the new domain. Do this before sending invitations. For a root domain, see the advanced instructions.

## Need help from an AI assistant?

Share our [AI setup guide](/ai-setup) with your preferred assistant. It provides an explicit, privacy-conscious checklist for walking you through the installation.

## Other ways to install

- [Detailed manual deployment, push notification configuration, and maintenance](https://github.com/harder-labs/daydropcal/blob/main/infra/manual-setup.md) for technical operators.
- [Azure infrastructure template](https://github.com/harder-labs/daydropcal/blob/main/infra/private.bicep) for infrastructure-as-code workflows.
- Local trial with Docker: clone the repository, run `docker compose up --build`, then open [localhost:8080/demo](http://localhost:8080/demo). No Azure account or email credentials are required.

Keep private backups of the three Blob containers (including photos), review hosting costs, and update to reviewed releases intentionally. If you no longer need the instance, export your content and confirm your backups before deleting its dedicated resource group.

[Try the demo](/demo) · [Create a calendar](/create-calendar) · [Explore content types](/content-types)
