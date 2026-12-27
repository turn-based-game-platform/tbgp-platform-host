var builder = DistributedApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// Infrastructure containers (PostgreSQL, Redis, RabbitMQ, the object storage, Seq) and the email provider's stub.
// Ports are pinned: a person and the E2E suite find the stack at the same addresses at every start. Every process
// gets the stack's addresses from here, as environment variables.
// ---------------------------------------------------------------------------

// PostgreSQL: services connect via the injected ConnectionStrings:Default, but
// the password must be stable so the data volume survives restarts.
var postgresPassword = builder.AddParameter("postgres-password", "dev");
var postgres = builder.AddPostgres("postgres", password: postgresPassword, port: 5432)
    .WithImageTag("18.3")
    // The cluster the services accept: the locale arguments are TestPostgres.InitDbArguments of Platform.Shared.Testing
    // (its package is for test projects only); the authentication arguments are the integration's own, which this replaces.
    .WithEnvironment(
        "POSTGRES_INITDB_ARGS",
        "--auth-host=scram-sha-256 --auth-local=scram-sha-256 --encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8 --locale=C.UTF-8")
    .WithDataVolume();

var identityDb = postgres.AddDatabase("identity-db", "identity_service");
var chatDb = postgres.AddDatabase("chat-db", "chat_service");
var gameDb = postgres.AddDatabase("game-db", "game_service");
var notificationDb = postgres.AddDatabase("notification-db", "notification_service");

var redis = builder.AddRedis("redis", port: 6379)
    .WithImageTag("8.6")
    .WithDataVolume();

// RabbitMQ: the services get the broker's connection string, credentials included, as RabbitMQ:Host. The credentials
// are pinned (guest/guest, never a password Aspire generates): the data volume keeps the user its first start created.
var rabbitUser = builder.AddParameter("rabbitmq-user", "guest");
var rabbitPassword = builder.AddParameter("rabbitmq-password", "guest");
var rabbitmq = builder.AddRabbitMQ("rabbitmq", userName: rabbitUser, password: rabbitPassword, port: 5672)
    .WithImageTag("4.3-management")
    .WithManagementPlugin(port: 15672)
    // The release's plugins: the image's and the shovel's, with which a failed message moves from its _error queue back.
    .WithBindMount(
        Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..", "tbgp-deploy", "config", "rabbitmq", "enabled_plugins")),
        "/etc/rabbitmq/enabled_plugins",
        isReadOnly: true)
    .WithDataVolume();

// The object storage: Garage, S3-compatible, one node set up at start (its layout and the one access key, which may
// create buckets — the Identity Service makes its own at start; the release takes that right once it is up, the local
// stack leaves it, a developer's). The services speak S3 only; the key is the local stack's throwaway one: Garage wants
// an id of "GK" and 32 hex digits, a secret of 64.
const string StorageRegion = "garage";
const string StorageAccessKey = "GK000000000000000000000000000000aa";
const string StorageSecretKey = "00000000000000000000000000000000000000000000000000000000000000aa";
var storage = builder.AddContainer("storage", "dxflrs/garage", "v2.5.0")
    .WithBindMount(Path.Combine(builder.AppHostDirectory, "garage.toml"), "/etc/garage.toml", isReadOnly: true)
    .WithArgs("/garage", "server", "--single-node", "--default-access-key")
    .WithEnvironment("GARAGE_DEFAULT_ACCESS_KEY", StorageAccessKey)
    .WithEnvironment("GARAGE_DEFAULT_SECRET_KEY", StorageSecretKey)
    // As the release logs it: Garage's lines at INFO, but the two modules a health probe goes through at WARN, plain text.
    .WithEnvironment("RUST_LOG", "garage=info,garage_net=warn,garage_api_admin=warn")
    .WithEnvironment("NO_COLOR", "1")
    .WithHttpEndpoint(port: 9000, targetPort: 3900, name: "s3")
    .WithVolume("garage-data", "/var/lib/garage");

// Seq: ingest on 5341 (the address every process sends its logs to), UI on 5342.
var seq = builder.AddContainer("seq", "datalust/seq:2026.1.17526")
    .WithEnvironment("ACCEPT_EULA", "Y")
    // Seq asks for an admin password at its first start unless sign-in is turned off, as it is here.
    .WithEnvironment("SEQ_FIRSTRUN_NOAUTHENTICATION", "true")
    .WithHttpEndpoint(port: 5341, targetPort: 5341, name: "ingest")
    .WithHttpEndpoint(port: 5342, targetPort: 80, name: "ui")
    .WithVolume("seq-data", "/data")
    .WithHttpHealthCheck("/health", endpointName: "ui");

// Seq's own configuration as code, the release's (its config/seq: the signals, the workspace, the dashboard, the
// retention policies): imported by a one-shot container once Seq is healthy, at every start, its state in Seq's data -
// written as the owner of that folder, the user `seq` of Seq's image.
builder.AddContainer("seq-setup", "datalust/seqcli", "2026.2.02708")
    .WithEntrypoint("sh")
    .WithArgs("/setup/setup.sh")
    .WithContainerRuntimeArgs("--user", "999:999")
    .WithEnvironment("SEQCLI_CONNECTION_SERVERURL", "http://seq")
    .WithBindMount(
        Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..", "tbgp-deploy", "config", "seq")),
        "/setup",
        isReadOnly: true)
    .WithVolume("seq-data", "/seqdata")
    .WaitFor(seq);

// The email provider's stub (WireMock.Net): the Identity Service sends its emails here instead of Resend, and the E2E
// suite reads the confirmation links from its request journal. Its answers are the mappings the Identity Service keeps
// for its own tests (stubs/resend in its repository) — one set for both, one WireMock.Net version for both.
var resendStub = builder.AddWireMock("resend-stub", port: 5400)
    .WithImageTag("2.30.0")
    .WithMappingsPath(Path.GetFullPath(Path.Combine(
        builder.AppHostDirectory, "..", "..", "..", "tbgp-identity-service", "stubs", "resend", "mappings")))
    .WithReadStaticMappings();

// ---------------------------------------------------------------------------
// Backend services.
// ---------------------------------------------------------------------------

// What a deployment's environment file gives the Identity Service, here as environment variables under the same keys:
// the database and Redis as connection strings, the broker, the object storage, the email provider's stub, Seq, the
// local owner and, once the player app exists below, its address; its appsettings.json holds none of it.
var identity = WithProcessEnvironment(builder.AddProject<Projects.IdentityService_Api>("identity"))
    .WithReference(identityDb, "Default")
    .WithReference(redis)
    .WithEnvironment("RabbitMQ__Host", rabbitmq)
    .WithEnvironment("ObjectStorage__ServiceUrl", storage.GetEndpoint("s3"))
    .WithEnvironment("ObjectStorage__Region", StorageRegion)
    .WithEnvironment("ObjectStorage__AccessKey", StorageAccessKey)
    .WithEnvironment("ObjectStorage__SecretKey", StorageSecretKey)
    // The email provider: its stub, with the one key the stub accepts.
    .WithEnvironment("Resend__ApiUrl", resendStub.GetEndpoint("http"))
    .WithEnvironment("Resend__ApiKey", "stub-resend-api-key")
    .WithEnvironment("Resend__SenderName", "Platform")
    .WithEnvironment("Resend__SenderEmail", "noreply@stub.invalid")
    // The brand on its pages: a neutral name; a deployment's own comes from its secrets.
    .WithEnvironment("Branding__Name", "Turn-Based Game Platform")
    // The local stack's owner, throwaway credentials like the rest of this file: the E2E suite makes its admins through it.
    .WithEnvironment("Owner__Email", "owner@test.com")
    .WithEnvironment("Owner__Password", "local-dev-passphrase")
    .WithEnvironment("Owner__Nickname", "platform-owner")
    // Every E2E player registers and signs in from this machine's one address: the attempt limits per client
    // address would stop the suite after a few players. The limits themselves are proven in identity's tests.
    .WithEnvironment("Auth__SignInLimit__PermitLimit", "10000")
    .WithEnvironment("Auth__RegistrationLimit__PermitLimit", "10000")
    // Access tokens live 75 seconds here, not the committed 5 minutes: longer than the BFFs' refresh window (a minute),
    // short enough for the E2E suite to wait one out and see the BFF renew it without a new sign-in.
    .WithEnvironment("Auth__AccessTokenLifetime", "00:01:15")
    .WithHttpEndpoint(port: 5100)
    .WaitFor(rabbitmq)
    .WaitFor(redis)
    .WaitFor(storage)
    .WaitFor(resendStub);

// What a deployment's environment file gives every process: the Seq sink — its name and its address —, Seq again as
// the receiver of its spans and metrics (OTLP over HTTP, its base path) and what the process shows a developer, the API
// document and an exception's stack in its error answer — on here, the local stack being a developer's (a deployment
// leaves both off).
IResourceBuilder<ProjectResource> WithProcessEnvironment(IResourceBuilder<ProjectResource> process) => process
    .WithEnvironment("Serilog__WriteTo__Seq__Name", "Seq")
    .WithEnvironment("Serilog__WriteTo__Seq__Args__serverUrl", seq.GetEndpoint("ingest"))
    .WithEnvironment("Telemetry__Endpoint", ReferenceExpression.Create($"{seq.GetEndpoint("ingest")}/ingest/otlp"))
    .WithEnvironment("Diagnostics__ApiDocument", "true")
    .WithEnvironment("Diagnostics__StackTraces", "true");

// What a deployment's environment file gives chat, game and notification, here as environment variables under the same
// keys: the broker (its connection string, credentials included), the identity provider and what every process gets.
// Their appsettings.json holds none of it; the database and Redis come from WithReference as connection strings.
IResourceBuilder<ProjectResource> WithServiceEnvironment(IResourceBuilder<ProjectResource> service) => WithProcessEnvironment(service)
    .WithEnvironment("RabbitMQ__Host", rabbitmq)
    .WithEnvironment("Auth__Authority", identity.GetEndpoint("http"));

var chat = WithServiceEnvironment(builder.AddProject<Projects.ChatService_Api>("chat"))
    .WithReference(chatDb, "Default")
    .WithReference(redis)
    .WithHttpEndpoint(port: 5101)
    .WaitFor(rabbitmq)
    .WaitFor(redis);

var game = WithServiceEnvironment(builder.AddProject<Projects.GameService_Api>("game"))
    .WithReference(gameDb, "Default")
    .WithReference(redis)
    .WithHttpEndpoint(port: 5102)
    .WaitFor(rabbitmq)
    .WaitFor(redis);

var notification = WithServiceEnvironment(builder.AddProject<Projects.NotificationService_Api>("notification"))
    .WithReference(notificationDb, "Default")
    .WithHttpEndpoint(port: 5103)
    .WaitFor(rabbitmq);

// ---------------------------------------------------------------------------
// BFFs.
// ---------------------------------------------------------------------------

// The local stack's throwaway client secret of both BFFs, the one the Identity Service seeds their clients with.
const string LocalClientSecret = "dev-secret-change-me";

// What a deployment's environment file gives a BFF, here as environment variables under the same keys: the services
// behind it, the identity provider, its client secret, its own public address (where the identity provider sends the
// browser back after a sign-in and after the Identity Service ended its sign-in, built from its own endpoint), the
// broker (the Identity Service's events that end an account's sessions) and what every process gets. Its
// appsettings.json holds none of it; Redis comes from WithReference as a connection string. And what the platform's
// release gives it: the platform's version — "local" here, the local stack being no release.
IResourceBuilder<ProjectResource> WithBffEnvironment(IResourceBuilder<ProjectResource> bff) => WithProcessEnvironment(bff)
    .WithEnvironment("Bff__IdentityUrl", identity.GetEndpoint("http"))
    .WithEnvironment("Bff__ChatUrl", chat.GetEndpoint("http"))
    .WithEnvironment("Bff__GameUrl", game.GetEndpoint("http"))
    .WithEnvironment("Bff__NotificationUrl", notification.GetEndpoint("http"))
    .WithEnvironment("Bff__Authority", identity.GetEndpoint("http"))
    .WithEnvironment("Bff__ClientSecret", LocalClientSecret)
    .WithEnvironment("Bff__RedirectUri", ReferenceExpression.Create($"{bff.GetEndpoint("http")}/signin-oidc"))
    .WithEnvironment("Bff__PostLogoutRedirectUri", ReferenceExpression.Create($"{bff.GetEndpoint("http")}/signout-callback-oidc"))
    .WithEnvironment("RabbitMQ__Host", rabbitmq)
    .WaitFor(rabbitmq)
    .WithEnvironment("Platform__Version", "local");

var userBff = WithBffEnvironment(builder.AddProject<Projects.UserBffService_Api>("user-bff"))
    .WithHttpEndpoint(port: 5200)
    .WithReference(redis)
    .WaitFor(redis)
    .WaitFor(identity);

var adminBff = WithBffEnvironment(builder.AddProject<Projects.AdminBffService_Api>("admin-bff"))
    .WithEnvironment("Bff__UserBffUrl", userBff.GetEndpoint("http"))
    .WithHttpEndpoint(port: 5300)
    .WithReference(redis)
    .WaitFor(redis)
    .WaitFor(identity);

// The Identity Service's addresses: where a sign-in without a return address lands (the player app), its own public
// address — the issuer of its tokens and the base of the confirmation link, local and plain http here — and the BFFs'
// clients, the same return addresses and secret the BFFs themselves get.
identity
    .WithEnvironment("Auth__DefaultReturnUrl", ReferenceExpression.Create($"{userBff.GetEndpoint("http")}/"))
    .WithEnvironment("Auth__PublicAddress", identity.GetEndpoint("http"))
    .WithEnvironment("Clients__UserBff__RedirectUri", ReferenceExpression.Create($"{userBff.GetEndpoint("http")}/signin-oidc"))
    .WithEnvironment("Clients__UserBff__PostLogoutRedirectUri", ReferenceExpression.Create($"{userBff.GetEndpoint("http")}/signout-callback-oidc"))
    .WithEnvironment("Clients__UserBff__ClientSecret", LocalClientSecret)
    .WithEnvironment("Clients__AdminBff__RedirectUri", ReferenceExpression.Create($"{adminBff.GetEndpoint("http")}/signin-oidc"))
    .WithEnvironment("Clients__AdminBff__PostLogoutRedirectUri", ReferenceExpression.Create($"{adminBff.GetEndpoint("http")}/signout-callback-oidc"))
    .WithEnvironment("Clients__AdminBff__ClientSecret", LocalClientSecret);

// The keys of the Identity Service's tokens (signing, encryption) and the certificate its Data Protection keys are
// encrypted under in its database: the local stack's throwaway ones, committed like the other local credentials and the
// same at every start, so the codes, refresh tokens, sign-in cookies and emailed links it issued stay readable.
var localKeys = Path.Combine(builder.AppHostDirectory, "LocalKeys");
identity
    .WithEnvironment("Auth__Keys__Signing", File.ReadAllText(Path.Combine(localKeys, "token-signing.pem")))
    .WithEnvironment("Auth__Keys__Encryption", File.ReadAllText(Path.Combine(localKeys, "token-encryption.pem")))
    .WithEnvironment("DataProtection__Certificate", File.ReadAllText(Path.Combine(localKeys, "key-ring-certificate.pem")))
    .WithEnvironment("DataProtection__CertificateKey", File.ReadAllText(Path.Combine(localKeys, "key-ring-certificate-key.pem")));

// ---------------------------------------------------------------------------
// Web apps.
// ---------------------------------------------------------------------------

// The player's web app from its sources, by Vite, a change of them shown at once; the release runs its image. It calls
// nothing yet, so it waits for nothing. The packages come as its lockfile names them: a start never changes it.
builder.AddViteApp("user-web-app", Path.GetFullPath(Path.Combine(
        builder.AppHostDirectory, "..", "..", "..", "tbgp-frontend", "apps", "user")))
    .WithPnpm(installArgs: ["--frozen-lockfile"])
    .WithEndpoint("http", endpoint => endpoint.Port = 5473);

builder.Build().Run();
