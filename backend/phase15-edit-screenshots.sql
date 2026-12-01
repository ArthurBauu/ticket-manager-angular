BEGIN;

ALTER TABLE tickets
  ADD COLUMN IF NOT EXISTS screenshot_revision INTEGER NOT NULL DEFAULT 0;

GRANT UPDATE, DELETE ON TABLE ticket_screenshots TO ticket_manager_app;

COMMIT;
