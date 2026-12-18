-- Scores waiting for osu! to confirm a map the service has not seen. One per player and map: the best one offered.
-- The scheduled job checks them, so a spell of refusals from osu! delays a score instead of failing the player's sync.
CREATE TABLE pending_scores (
  ruleset TEXT NOT NULL,
  user_id INTEGER NOT NULL REFERENCES users(id), map_id INTEGER NOT NULL,
  score_id TEXT NOT NULL CHECK(length(score_id) = 32), md5 TEXT NOT NULL CHECK(length(md5) = 32),
  pp REAL NOT NULL, summary TEXT NOT NULL CHECK(length(summary) <= 4096),
  received_at INTEGER NOT NULL, attempted_at INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY(ruleset, user_id, map_id)
) WITHOUT ROWID;
