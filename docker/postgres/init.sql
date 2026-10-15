-- Creates one database + user per service (matches appsettings.Development.json).
-- Runs once on first container start (docker-entrypoint-initdb.d).

CREATE USER identity_service_user WITH PASSWORD 'dev';
CREATE DATABASE identity_service OWNER identity_service_user;

CREATE USER chat_service_user WITH PASSWORD 'dev';
CREATE DATABASE chat_service OWNER chat_service_user;

CREATE USER game_service_user WITH PASSWORD 'dev';
CREATE DATABASE game_service OWNER game_service_user;

CREATE USER notification_service_user WITH PASSWORD 'dev';
CREATE DATABASE notification_service OWNER notification_service_user;