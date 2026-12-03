-- Rol con el que se conecta la API: solo lee y escribe filas, sin DDL.
--
-- Idempotente: se puede correr de nuevo sin romper nada.
-- Correlo como el rol que crea las tablas (el que aplica las migraciones):
-- "postgres" en Supabase. Los DEFAULT PRIVILEGES valen para las tablas que cree ese rol.
--
-- La contraseña NO va acá (el repo es público). Seteala aparte, por ejemplo con
-- psql: \password finance_app

DO $$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'finance_app') THEN
        CREATE ROLE finance_app LOGIN NOINHERIT
            NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
    END IF;
    EXECUTE format('GRANT CONNECT ON DATABASE %I TO finance_app', current_database());
END $$;

-- Supabase activa RLS en todas las tablas de public (event trigger ensure_rls) para
-- bloquear su API pública (anon/authenticated), sin policies. La API separa a los
-- usuarios filtrando por UserId, así que su rol saltea RLS.
-- Pendiente: reemplazarlo por policies por usuario (RLS de verdad).
ALTER ROLE finance_app BYPASSRLS;

-- Un request no puede quedar colgado más que el timeout del Lambda (30 s).
ALTER ROLE finance_app SET statement_timeout = '20s';

GRANT USAGE ON SCHEMA public TO finance_app;
REVOKE CREATE ON SCHEMA public FROM finance_app;

-- Tablas existentes: solo DML (sin TRUNCATE, REFERENCES ni TRIGGER).
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO finance_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO finance_app;

-- La app no necesita el historial de migraciones.
DO $$
BEGIN
    IF to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN
        REVOKE ALL ON TABLE public."__EFMigrationsHistory" FROM finance_app;
    END IF;
END $$;

-- Tablas y secuencias que creen las migraciones futuras.
ALTER DEFAULT PRIVILEGES IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO finance_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO finance_app;
