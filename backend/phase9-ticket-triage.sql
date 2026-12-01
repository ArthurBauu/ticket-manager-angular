BEGIN;

ALTER TABLE tickets
  ADD COLUMN ai_suggested_priority VARCHAR(20)
    CHECK (ai_suggested_priority IN ('low', 'medium', 'high')),
  ADD COLUMN ai_urgency VARCHAR(20)
    CHECK (ai_urgency IN ('normal', 'high', 'critical')),
  ADD COLUMN ai_category VARCHAR(80),
  ADD COLUMN ai_rationale TEXT,
  ADD COLUMN ai_confidence NUMERIC(4, 3)
    CHECK (ai_confidence BETWEEN 0 AND 1),
  ADD COLUMN triage_state VARCHAR(20) NOT NULL DEFAULT 'pending'
    CHECK (triage_state IN ('pending', 'completed', 'unavailable'));

COMMIT;