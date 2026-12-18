-- Creates/updates the least-privilege runtime login role. Run as the owner with: psql -v ON_ERROR_STOP=1 -v pw=<password> -f runtime-role.sql
SELECT 'CREATE ROLE nx_app NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS'
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_app') \gexec
SELECT 'CREATE ROLE nx_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS'
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') \gexec
ALTER ROLE nx_runtime WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD :'pw';
GRANT nx_app TO nx_runtime;
