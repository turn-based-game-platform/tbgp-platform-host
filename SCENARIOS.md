# Scenarios

What a player, an admin, the owner and the system do on the platform, one step at a time, and what serves each step.
Two tables: **actions** — one step each, taken from a ready state (its precondition), not from the sign-in — and
**journeys** — chains of actions from registration to an outcome, each one E2E test.

The catalog is checked against the running local stack by `ScenarioMatrixTests` (`tests/Platform.Consistency.Tests`):

- every operation in a process's OpenAPI document (`/openapi/v1.json` of the four services and both BFFs) serves some
  step, and a step marked `done` names only operations that exist — an operation no step uses is a forgotten scenario
  or a dead endpoint;
- every push of the notification hub and every integration event of the contracts package appears in some step, and
  a step names only real ones;
- a journey names an existing E2E test and existing steps.

**Not checked by a machine:** *Actor calls* — what a BFF forwards is a path prefix of its proxy, not an operation in
its document, so the E2E journeys prove the forwarding; *Proven by* of the services' own tests (they live in other
repositories). The OpenID Connect endpoints (`/connect/*`), a BFF's return from the identity provider's end of a
sign-in (`/signout-callback-oidc`) and the SignalR hub (`/hubs/notifications`) are served outside any OpenAPI document,
and the object store has none: they are listed, not checked.

**A change of an endpoint, a push or an event changes this file in the same commit, and the other way round.**

## Format

The machine reads these columns strictly; a cell it cannot read fails the check, naming the row and the column.

| Column | Format |
|---|---|
| ID | `AREA-NN` |
| Actor | `Player`, `Admin`, `Owner` or `System` |
| Served by | `service METHOD /path`, one per line (`<br>`); `—` for none. Services: `identity`, `chat`, `game`, `notification`, `user-bff`, `admin-bff`. Paths as the OpenAPI document writes them |
| Events → pushes | `SomethingEvent → OnPush, OnPush`, one event per line; an event with no push is written alone; `—` for none |
| Proven by | test class names separated by `;`; `—` for none. A `done` step names at least one |
| Status | `done` — works today and is tested; otherwise the release that brings it (`0.4.3`) |
| Steps (journeys) | action IDs separated by `→` |
| E2E test (journeys) | `Class.Method` of the E2E suite |

## Actions

| ID | Actor | Action | Precondition | Actor calls | Served by | Events → pushes | Proven by | Status |
|---|---|---|---|---|---|---|---|---|
| AUTH-01 | Player | Register an account; the confirmation email goes out | Not registered | Identity pages in the browser: `GET /register`, `POST /register` | identity GET /register<br>identity POST /register<br>identity GET /register/sent | — | AccountPagesTests; SignInProtectionTests; QuickGameScenarioTests | done |
| AUTH-02 | Player | Ask for the confirmation email again | Registered, the e-mail not confirmed | Identity page: `POST /resend-confirmation` | identity POST /resend-confirmation | — | AccountPagesTests; SignInProtectionTests | done |
| AUTH-03 | Player | Confirm the e-mail by the emailed link | Registered, the email received | The link opens the identity page `GET /confirm-email` | identity GET /confirm-email | — | AccountPagesTests; AdminPlayersTests; QuickGameScenarioTests | done |
| AUTH-04 | Player | Sign in to the player app | E-mail confirmed; not banned or deactivated | user-bff `GET /login` → identity sign-in page → user-bff `GET /signin-oidc` | user-bff GET /login<br>identity GET /connect/authorize<br>identity GET /login<br>identity POST /login<br>user-bff GET /signin-oidc<br>identity POST /connect/token | — | AuthFlowTests; BffAccessTests; QuickGameScenarioTests | done |
| AUTH-05 | Admin | Sign in to the admin app | Admin rights (an admin or the owner) | admin-bff `GET /login` → identity sign-in page → admin-bff `GET /signin-oidc` | admin-bff GET /login<br>identity GET /connect/authorize<br>identity GET /login<br>identity POST /login<br>admin-bff GET /signin-oidc<br>identity POST /connect/token | — | AuthFlowTests; BffAccessTests; OwnerAndAdminsScenarioTests | done |
| AUTH-06 | Player | Stay signed in: the BFF renews the access token before it expires, an expired one too | Signed in | Any user-bff `/api` call | identity POST /connect/token | — | AuthFlowTests; BffTests; BffAccessTests; TokenRefreshScenarioTests | done |
| AUTH-07 | Player | Sign out of the player app, and of the identity provider with it | Signed in | user-bff `POST /logout` (a form) → identity ends its sign-in → user-bff `GET /signout-callback-oidc` | user-bff POST /logout<br>identity POST /connect/revoke<br>identity GET /connect/endsession<br>user-bff GET /signout-callback-oidc | — | BffTests; EndSessionTests; BffAccessTests; SignOutScenarioTests | done |
| AUTH-08 | Admin | Sign out of the admin app, and of the identity provider with it | Signed in to the admin app | admin-bff `POST /logout` (a form) → identity ends its sign-in → admin-bff `GET /signout-callback-oidc` | admin-bff POST /logout<br>identity POST /connect/revoke<br>identity GET /connect/endsession<br>admin-bff GET /signout-callback-oidc | — | BffTests; EndSessionTests; BffAccessTests; SignOutScenarioTests | done |
| AUTH-09 | Player | Sign in again in the same browser after signing out: the identity provider asks for the password | Signed out | user-bff `GET /login` → identity sign-in page | user-bff GET /login<br>identity GET /connect/authorize<br>identity GET /login | — | EndSessionTests; SignOutScenarioTests | done |
| AUTH-10 | Player | Change own password; every other sign-in of the account ends, this browser's stays | Signed in | Identity page in the browser: `GET /account/password`, `POST /account/password` | identity GET /account/password<br>identity POST /account/password | AccountCredentialsChangedEvent | PasswordChangeTests; AccessEndingEventsTests; SignInProtectionTests; AccountSessionsEndTests; AccountAccessEndedConsumerTests | 0.4.4 |
| AUTH-11 | Player | Reset a forgotten password by e-mail; every sign-in of the account ends, and the account is told | E-mail confirmed | Identity pages in the browser: `GET /forgot-password`, `POST /forgot-password`, the emailed link `GET /reset-password`, `POST /reset-password` | identity GET /forgot-password<br>identity POST /forgot-password<br>identity GET /forgot-password/sent<br>identity GET /reset-password<br>identity POST /reset-password | AccountCredentialsChangedEvent | PasswordResetTests; SignInProtectionTests; ResendEmailSenderTests; AccountSessionsEndTests; AccountAccessEndedConsumerTests | 0.4.4 |
| AUTH-12 | Player | Sign in to the admin app without admin rights: refused, and the app is told why (`/?signInError=Bff.SignInDenied`) | E-mail confirmed, no admin rights | admin-bff `GET /login` → identity sign-in page → admin-bff `GET /signin-oidc` | admin-bff GET /login<br>identity GET /connect/authorize<br>identity GET /login<br>identity POST /login<br>admin-bff GET /signin-oidc | — | BffTests; AuthFlowTests; AccessScenarioTests; OwnerAndAdminsScenarioTests | done |
| AUTH-13 | Player | Change own e-mail address by a link sent to the new one; every other sign-in of the account ends, this browser's stays, and the previous address is told | Signed in | Identity pages in the browser: `GET /account/email`, `POST /account/email`, the emailed link `GET /account/email/confirm`, `POST /account/email/confirm` | identity GET /account/email<br>identity POST /account/email<br>identity GET /account/email/confirm<br>identity POST /account/email/confirm | AccountCredentialsChangedEvent | EmailChangeTests; AccessEndingEventsTests; SignInProtectionTests; ResendEmailSenderTests; AccountSessionsEndTests; AccountAccessEndedConsumerTests | 0.4.4 |
| PLR-01 | Player | See own profile, under the one id of the account | Signed in | user-bff `GET /api/players/me` | identity GET /players/me | — | PlayerEndpointsTests; OneIdentityTests; BanScenarioTests | done |
| PLR-02 | Player | Find players by a part of the nickname or the display name | Signed in | user-bff `GET /api/players` | identity GET /players | — | PlayerPickerTests; PlayerEndpointsTests | done |
| PLR-03 | Player | See another player's profile | Signed in | user-bff `GET /api/players/{id}` | identity GET /players/{id} | — | PlayerEndpointsTests | done |
| PLR-04 | Player | See several players at once (the names and badges in a list) | Signed in | user-bff `GET /api/players/by-ids` | identity GET /players/by-ids | — | PlayerEndpointsTests | done |
| PLR-05 | Player | Change own nickname | Signed in | user-bff `PUT /api/players/me/nickname` | identity PUT /players/me/nickname | — | PlayerEndpointsTests; RequestValidationTests | done |
| PLR-06 | Player | Upload an avatar | Signed in | user-bff `PUT /api/players/me/avatar` | identity PUT /players/me/avatar | — | AvatarUploadTests; RequestBodyLimitTests; BodyLimitSyncTests; AvatarScenarioTests | done |
| PLR-07 | Player | See an avatar in the size the screen needs (64, 128, 256), kept by the browser for good at its version | Signed in, an avatar uploaded | user-bff `GET /avatars/{id}` (an `<img>`: no `X-CSRF`) | identity GET /players/{id}/avatar | — | AvatarUploadTests; BffAccessTests; AvatarScenarioTests | done |
| PLR-08 | Player | Deactivate own account | Signed in, not the owner | user-bff `DELETE /api/accounts/me` | identity DELETE /accounts/me | AccountDeactivatedEvent | PlayerEndpointsTests; AccessEndingEventsTests; BanScenarioTests | done |
| PLR-09 | Player | Block another player: no messages or invites from them | Signed in | — | — | — | — | 0.6.0 |
| PLR-10 | Player | Set own display name (optional, any language) or clear it | Signed in | user-bff `PUT /api/players/me/display-name` | identity PUT /players/me/display-name | — | PlayerEndpointsTests | done |
| CHAT-01 | Player | Start a conversation with another player, or reopen it | Signed in | user-bff `POST /api/conversations` | chat POST /conversations | — | FindOrCreateRaceTests; ChatDialogScenarioTests | done |
| CHAT-02 | Player | List own conversations | Signed in | user-bff `GET /api/conversations` | chat GET /conversations | — | ChatQueryTests | done |
| CHAT-03 | Player | Send a message | A participant | user-bff `POST /api/conversations/{id}/messages` | chat POST /conversations/{id}/messages | MessageSentEvent → OnMessageReceived, OnAdminFeedUpdated | ChatEndpointsTests; MessageSentConsumerPushTests; RealtimeAndTraceScenarioTests | done |
| CHAT-04 | Player | Read a conversation's messages | A participant | user-bff `GET /api/conversations/{id}/messages` | chat GET /conversations/{id}/messages | — | ChatEndpointsTests; ChatListTests; ChatDialogScenarioTests | done |
| CHAT-05 | Player | Delete own message | The sender | user-bff `DELETE /api/conversations/{id}/messages/{messageId}` | chat DELETE /conversations/{id}/messages/{messageId} | — | ChatEndpointsTests; ChatDialogScenarioTests | done |
| INV-01 | Player | Invite the other participant to a game (an expired pending invite of the conversation is closed first) | A participant, no pending invite | user-bff `POST /api/conversations/{id}/invites` | chat POST /conversations/{id}/invites | InviteCreatedEvent → OnInviteReceived, OnAdminFeedUpdated<br>InviteExpiredEvent → OnInviteStatusChanged, OnAdminFeedUpdated | ChatBusinessLogTests; InviteConsumersTests; QuickGameScenarioTests | done |
| INV-02 | Player | See own active invites | Signed in | user-bff `GET /api/invites/mine` | chat GET /invites/mine | — | ChatListTests | done |
| INV-03 | Player | Open an invite | The inviter or the invitee | user-bff `GET /api/invites/{id}` | chat GET /invites/{id} | — | ChatEndpointsTests | done |
| INV-04 | Player | Accept an invite: the game starts | The invitee, the invite pending | user-bff `POST /api/invites/{id}/accept` | chat POST /invites/{id}/accept | InviteAcceptedEvent → OnInviteStatusChanged, OnAdminFeedUpdated<br>GameSessionStartedEvent → OnSessionStarted, OnAdminFeedUpdated | ChatEndpointsTests; GameConsumersTests; RealtimeAndTraceScenarioTests | done |
| INV-05 | Player | Decline an invite | The invitee, the invite pending | user-bff `POST /api/invites/{id}/decline` | chat POST /invites/{id}/decline | InviteDeclinedEvent → OnInviteStatusChanged, OnAdminFeedUpdated | ChatBusinessLogTests; InviteConsumersTests | done |
| INV-06 | Player | Cancel own invite | The inviter, the invite pending | user-bff `POST /api/invites/{id}/cancel` | chat POST /invites/{id}/cancel | InviteCancelledEvent → OnInviteStatusChanged, OnAdminFeedUpdated | ChatEndpointsTests; InviteConsumersTests | done |
| GAME-01 | Player | List own games | Signed in | user-bff `GET /api/sessions/mine` | game GET /sessions/mine | — | GameListTests; QuickGameScenarioTests | done |
| GAME-02 | Player | See a game in own view (hidden information stays hidden) | A participant | user-bff `GET /api/sessions/{id}` | game GET /sessions/{id} | — | GameEndpointsTests; QuickGameScenarioTests | done |
| GAME-03 | Player | Place own setup; the last one placed starts the game | A participant of a game with a setup phase | user-bff `POST /api/sessions/{id}/setup` | game POST /sessions/{id}/setup | GameSessionStartedEvent → OnSessionStarted, OnAdminFeedUpdated | GameEndpointsTests; GameBusinessLogTests | done |
| GAME-04 | Player | Make a turn | Own turn | user-bff `POST /api/sessions/{id}/turns` | game POST /sessions/{id}/turns | GameTurnMadeEvent → OnGameStateChanged, OnAdminFeedUpdated | GameEndpointsTests; GameConsumersTests; QuickGameScenarioTests | done |
| GAME-05 | Player | Make the turn that ends the game | Own turn | user-bff `POST /api/sessions/{id}/turns` | game POST /sessions/{id}/turns | GameSessionFinishedEvent → OnSessionFinished, OnAdminFeedUpdated<br>GameTurnMadeEvent → OnGameStateChanged, OnAdminFeedUpdated | GameEndpointsTests; GameConsumersTests; QuickGameScenarioTests | done |
| GAME-06 | Player | Play a real game (tic-tac-toe, battleship, reversi) to its end through the platform; an invite starts only the stub game today | Two players in a conversation | — | — | — | — | 0.7.0 |
| GAME-07 | System | End a game whose player let the turn time run out | A game in progress | — | — | — | — | 0.7.0 |
| ADM-01 | Admin | Find accounts in the registry | An admin session | admin-bff `GET /api/admin/accounts` | identity GET /admin/accounts | — | AdminPlayersTests; OwnerAndAdminsScenarioTests | done |
| ADM-02 | Admin | Ban a player | The player is not an admin or the owner | admin-bff `POST /api/admin/accounts/{id}/ban` | identity POST /admin/accounts/{id}/ban | UserBannedEvent → OnAdminFeedUpdated | PlayerEndpointsTests; AdminPlayersTests; OneIdentityTests; BanScenarioTests | done |
| ADM-03 | Player | Learn at once of own ban: the push reaches each of the banned player's own connections before it closes | Signed in, connected to live updates | Nothing: the hub pushes it on the player's connection (user-bff `GET /hubs/notifications`) | notification GET /hubs/notifications | UserBannedEvent → OnUserBanned | OneIdentityTests; PushEventIdTests; AccountAccessEndedConsumerTests; BanScenarioTests | done |
| ADM-04 | Admin | Lift a ban | The player is banned | admin-bff `POST /api/admin/accounts/{id}/unban` | identity POST /admin/accounts/{id}/unban | — | PlayerEndpointsTests; OwnerAndAdminsTests | done |
| ADM-05 | Admin | Deactivate a player | The player is not an admin or the owner | admin-bff `POST /api/admin/accounts/{id}/deactivate` | identity POST /admin/accounts/{id}/deactivate | AccountDeactivatedEvent | PlayerEndpointsTests; OwnerAndAdminsTests; AccessEndingEventsTests | done |
| ADM-06 | Admin | Reactivate a player | The player is deactivated | admin-bff `POST /api/admin/accounts/{id}/reactivate` | identity POST /admin/accounts/{id}/reactivate | — | PlayerEndpointsTests; OwnerAndAdminsTests | done |
| ADM-07 | Admin | Read any conversation, deleted messages included | An admin session | admin-bff `GET /api/admin/conversations/{id}/messages` | chat GET /admin/conversations/{id}/messages | — | ChatEndpointsTests; ChatListTests; ChatDialogScenarioTests | done |
| ADM-08 | Admin | Post a system message to a conversation; its participants see it when they next read the conversation | An admin session | admin-bff `POST /api/admin/conversations/{id}/broadcast` | chat POST /admin/conversations/{id}/broadcast | SystemBroadcastSentEvent → OnAdminFeedUpdated | ChatEndpointsTests; ChatBusinessLogTests | done |
| ADM-09 | Player | See an admin's system message live | A participant, connected to live updates | — | — | SystemBroadcastSentEvent → OnSystemBroadcast | — | 0.6.0 |
| ADM-10 | Admin | Browse every game session | An admin session | admin-bff `GET /api/admin/sessions` | game GET /admin/sessions | — | GameEndpointsTests; GameListTests | done |
| ADM-11 | Admin | Read a game's history | An admin session | admin-bff `GET /api/admin/sessions/{id}/history` | game GET /admin/sessions/{id}/history | — | GameListTests; AdminJourneyScenarioTests | done |
| ADM-12 | Admin | End a game with a verdict (a win, a draw or no result) | A game not finished | admin-bff `POST /api/admin/sessions/{id}/force-finish` | game POST /admin/sessions/{id}/force-finish | GameSessionFinishedEvent → OnSessionFinished, OnAdminFeedUpdated | ForceFinishEndpointTests; GameBusinessLogTests; AdminJourneyScenarioTests | done |
| ADM-13 | Admin | Roll a game back to an earlier step | A game with turns | admin-bff `POST /api/admin/sessions/{id}/rollback` | game POST /admin/sessions/{id}/rollback | GameSessionRolledBackEvent → OnGameStateChanged, OnAdminFeedUpdated | GameBusinessLogTests; GameConsumersTests; AdminJourneyScenarioTests | done |
| ADM-14 | Admin | See every component's version and readiness | An admin session | admin-bff `GET /api/admin/systems` | admin-bff GET /api/admin/systems<br>identity GET /version<br>identity GET /ready<br>chat GET /version<br>chat GET /ready<br>game GET /version<br>game GET /ready<br>notification GET /version<br>notification GET /ready<br>user-bff GET /version<br>user-bff GET /ready | — | SystemsOverviewTests; AdminJourneyScenarioTests | done |
| ADM-15 | Owner | List the email templates | The owner's admin session | admin-bff `GET /api/admin/email-templates` | identity GET /admin/email-templates | — | EmailTemplateEndpointsTests | done |
| ADM-16 | Owner | Open an email template | The owner's admin session | admin-bff `GET /api/admin/email-templates/{id}` | identity GET /admin/email-templates/{id} | — | EmailTemplateEndpointsTests | done |
| ADM-17 | Owner | Create an email template (with its variables) | The owner's admin session | admin-bff `POST /api/admin/email-templates` | identity POST /admin/email-templates | — | EmailTemplateEndpointsTests; RequestBodyLimitTests; BodyLimitSyncTests | done |
| ADM-18 | Owner | Edit an email template (with its variables) | The owner's admin session | admin-bff `PATCH /api/admin/email-templates/{id}` | identity PATCH /admin/email-templates/{id} | — | EmailTemplateEndpointsTests; RequestBodyLimitTests; BodyLimitSyncTests | done |
| ADM-19 | Owner | Delete an email template | The owner's admin session | admin-bff `DELETE /api/admin/email-templates/{id}` | identity DELETE /admin/email-templates/{id} | — | EmailTemplateEndpointsTests | done |
| ADM-20 | Owner | Publish an email template | The owner's admin session | admin-bff `POST /api/admin/email-templates/{id}/publish` | identity POST /admin/email-templates/{id}/publish | — | EmailTemplateEndpointsTests | done |
| ADM-21 | Admin | Follow the live admin feed (every event of the platform) | An admin session | admin-bff `GET /hubs/notifications` (SignalR) | notification GET /hubs/notifications | — | NotificationsHubTests; BffAccessTests | done |
| OWN-01 | Owner | Make a player an admin | The player is not banned or deactivated | admin-bff `POST /api/admin/accounts/{id}/grant-admin` | identity POST /admin/accounts/{id}/grant-admin | — | OwnerAndAdminsTests; OwnerAndAdminsScenarioTests | done |
| OWN-02 | Owner | Take admin rights away | The account is an admin | admin-bff `POST /api/admin/accounts/{id}/revoke-admin` | identity POST /admin/accounts/{id}/revoke-admin | AdminRightsRevokedEvent | OwnerAndAdminsTests; AccessEndingEventsTests; OwnerAndAdminsScenarioTests | done |
| RT-01 | Player | Connect to live updates | Signed in | user-bff `GET /hubs/notifications` (SignalR) | notification GET /hubs/notifications | — | NotificationsHubTests; RealtimeAndTraceScenarioTests | done |
| PLAT-01 | Player | See the platform's version | Signed in | user-bff `GET /api/platform/version` | user-bff GET /api/platform/version | — | BffAccessTests; AdminJourneyScenarioTests | done |
| SYS-01 | System | Check that each process is alive | — | The orchestrator, inside the network | identity GET /health<br>chat GET /health<br>game GET /health<br>notification GET /health<br>user-bff GET /health<br>admin-bff GET /health | — | ProcessEndpointsTests; BffAccessTests | done |
| SYS-02 | System | Check that each process is ready to serve | — | The orchestrator, inside the network | identity GET /ready<br>chat GET /ready<br>game GET /ready<br>notification GET /ready<br>user-bff GET /ready<br>admin-bff GET /ready | — | ReadinessTests; BffAccessTests | done |
| SYS-03 | System | Read each process's build version | — | The orchestrator or an operator, inside the network | identity GET /version<br>chat GET /version<br>game GET /version<br>notification GET /version<br>user-bff GET /version<br>admin-bff GET /version | — | ProcessEndpointsTests; BffAccessTests | done |
| SYS-04 | System | End at once what an account whose access was taken away holds: a ban or a closed account — every session of both apps and every hub connection; admin rights taken — the admin app's sessions and the admin connections | An account's access taken away | Nothing: the Identity Service's events reach both BFFs and the hub | notification GET /hubs/notifications | UserBannedEvent<br>AccountDeactivatedEvent<br>AdminRightsRevokedEvent | BffSessionEndTests; AccountSessionsEndTests; AccountAccessEndedConsumerTests; BanScenarioTests; OwnerAndAdminsScenarioTests | done |

## Journeys

| ID | Journey | Steps | E2E test | Status |
|---|---|---|---|---|
| J-01 | Two players play a quick game from an invite, turn by turn, until one finishes it | AUTH-01 → AUTH-03 → AUTH-04 → CHAT-01 → INV-01 → INV-04 → GAME-02 → GAME-04 → GAME-05 | QuickGameScenarioTests.AnAcceptedInvite_StartsAGame_WhoseTurnsAlternate_UntilItFinishes | done |
| J-02 | Two players exchange a message; a deleted one is hidden from them, and an admin still sees it | AUTH-01 → AUTH-03 → AUTH-04 → CHAT-01 → CHAT-03 → CHAT-04 → CHAT-05 → OWN-01 → AUTH-05 → ADM-07 | ChatDialogScenarioTests.TwoPlayers_ExchangeAMessage_AndADeletedOneIsHiddenFromThem | done |
| J-03 | An admin bans a player, who is told so at once on the hub; the connection closes, the session ends, and the player can no longer sign in | AUTH-01 → AUTH-03 → AUTH-04 → OWN-01 → AUTH-05 → AUTH-04 → RT-01 → ADM-02 → ADM-03 → SYS-04 → AUTH-04 | BanScenarioTests.AdminBan_ReachesThePlayersHub_EndsTheirSession_AndBlocksTheirLogin | done |
| J-04 | A player connected to the hub deactivates own account: the connection closes, the session ends, and they can no longer sign in | AUTH-01 → AUTH-03 → AUTH-04 → RT-01 → PLR-08 → SYS-04 → AUTH-04 | BanScenarioTests.Deactivation_EndsThePlayersSessionAndHub_AndBlocksTheirLogin | done |
| J-05 | The owner makes a player an admin and takes the right back: the admin app's session and connection end at once, the player app's stay | AUTH-01 → AUTH-03 → AUTH-12 → OWN-01 → AUTH-05 → ADM-01 → ADM-21 → AUTH-04 → RT-01 → OWN-02 → SYS-04 → AUTH-12 → AUTH-04 | OwnerAndAdminsScenarioTests.TheOwner_MakesAnAdmin_AndTakesTheRightBack | done |
| J-06 | A caller without a session is stopped by either BFF | PLR-01 → ADM-01 | AccessScenarioTests.AnAnonymousCaller_IsStoppedByTheBff | done |
| J-07 | A player outside a conversation does not find it | AUTH-01 → AUTH-03 → AUTH-04 → CHAT-01 → CHAT-04 | AccessScenarioTests.APlayerOutsideAConversation_DoesNotFindIt | done |
| J-08 | An admin signed in to the player app has no admin routes there | AUTH-01 → AUTH-03 → OWN-01 → AUTH-04 → ADM-01 | AccessScenarioTests.AnAdminInThePlayerApp_HasNoAdminRoutes | done |
| J-09 | An admin ends a game with a verdict, then rolls it back and reopens it | AUTH-01 → AUTH-03 → AUTH-04 → CHAT-01 → INV-01 → INV-04 → GAME-04 → OWN-01 → AUTH-05 → ADM-11 → ADM-12 → GAME-02 → ADM-13 | AdminJourneyScenarioTests.AnAdmin_EndsAGameWithAVerdict_AndReopensIt | done |
| J-10 | An admin sees every component ready, with its version and the revision it was built from, and the player's app shows the same platform version | OWN-01 → AUTH-05 → ADM-14 → AUTH-04 → PLAT-01 | AdminJourneyScenarioTests.TheSystemsOverview_CoversEveryComponent | done |
| J-11 | Pushes reach a player through the hub, and one trace crosses the broker into the game service and the notification service | AUTH-01 → AUTH-03 → AUTH-04 → RT-01 → CHAT-01 → CHAT-03 → INV-01 → INV-04 | RealtimeAndTraceScenarioTests.Pushes_ReachTheHub_AndOneTrace_CrossesTheBroker | done |
| J-12 | A player uploads an avatar, and another player's page shows it as an `<img>` reads it, kept by the browser for good | AUTH-01 → AUTH-03 → AUTH-04 → PLR-06 → PLR-01 → PLR-03 → PLR-07 | AvatarScenarioTests.APlayersAvatar_ShouldReachAnotherPlayersImg_AndStayInTheBrowser | done |
| J-13 | A player signs out, and a new sign-in in the same browser asks for the password | AUTH-01 → AUTH-03 → AUTH-04 → AUTH-07 → AUTH-09 | SignOutScenarioTests.SigningOut_EndsTheSignInAtTheIdentityService | done |
| J-14 | An admin signs out of the admin app, and a new sign-in in the same browser asks for the password | AUTH-01 → AUTH-03 → OWN-01 → AUTH-05 → AUTH-08 → AUTH-09 | SignOutScenarioTests.SigningOut_EndsTheSignInAtTheIdentityService | done |
| J-15 | A signed-in player outlives the access token, and the BFF renews it without a new sign-in | AUTH-01 → AUTH-03 → AUTH-04 → AUTH-06 → PLR-01 | TokenRefreshScenarioTests.AnExpiredAccessToken_IsRenewedWithoutANewSignIn | done |
| J-16 | A player signing in to the admin app is refused, and the app is told why | AUTH-01 → AUTH-03 → AUTH-12 | AccessScenarioTests.APlayerSigningInToTheAdminApp_IsSentToTheAppNamingWhy | done |
