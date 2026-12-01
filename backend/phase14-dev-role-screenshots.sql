BEGIN;

ALTER TABLE users DROP CONSTRAINT IF EXISTS users_role_check;
ALTER TABLE users
  ADD CONSTRAINT users_role_check CHECK (role IN ('user', 'dev', 'admin'));

ALTER TABLE tickets
  ADD COLUMN IF NOT EXISTS screenshot_content_type VARCHAR(30);

CREATE TABLE IF NOT EXISTS ticket_screenshots (
  ticket_id INTEGER PRIMARY KEY REFERENCES tickets(id),
  content_type VARCHAR(30) NOT NULL,
  data BYTEA NOT NULL
);

GRANT SELECT, INSERT ON TABLE ticket_screenshots TO ticket_manager_app;

-- Permet d'anonymiser le nom de l'acteur d'un historique lors de la suppression de son compte.
GRANT UPDATE (actor_username) ON TABLE ticket_history TO ticket_manager_app;

COMMIT;
