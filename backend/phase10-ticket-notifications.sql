BEGIN;

CREATE TABLE ticket_notifications (
  id INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  recipient_user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  ticket_id INTEGER NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
  title VARCHAR(120) NOT NULL,
  message VARCHAR(1000) NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
  read_at TIMESTAMPTZ,
  UNIQUE (recipient_user_id, ticket_id)
);

CREATE INDEX ticket_notifications_inbox_idx
  ON ticket_notifications (recipient_user_id, read_at, created_at DESC);

GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE ticket_notifications TO ticket_manager_app;
GRANT USAGE, SELECT ON SEQUENCE ticket_notifications_id_seq TO ticket_manager_app;

COMMIT;