BEGIN;

ALTER TABLE tickets
  ADD COLUMN IF NOT EXISTS creator_username_snapshot VARCHAR(50),
  ADD COLUMN IF NOT EXISTS assignee_username_snapshot VARCHAR(50),
  ADD COLUMN IF NOT EXISTS deleted_by_username_snapshot VARCHAR(50);

COMMIT;
