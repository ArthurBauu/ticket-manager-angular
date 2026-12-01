BEGIN;

ALTER TABLE tickets
  ADD COLUMN created_by INTEGER REFERENCES users(id) ON DELETE SET NULL;

CREATE INDEX tickets_created_by_idx ON tickets(created_by);

COMMIT;