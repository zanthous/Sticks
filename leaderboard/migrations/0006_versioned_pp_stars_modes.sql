-- Track PP difficulty_version on totals, optional ruleset/standard star ratings,
-- and preserve R2 replays across legitimate in-place PP recalculations.
ALTER TABLE scores ADD COLUMN star_rating REAL;
ALTER TABLE map_details ADD COLUMN standard_stars REAL;
ALTER TABLE totals ADD COLUMN difficulty_version INTEGER NOT NULL DEFAULT 0;

DROP VIEW calculated_totals;
CREATE VIEW calculated_totals AS
  WITH eligible_scores AS (
    SELECT s.ruleset, s.user_id, s.generation, s.map_id, s.played_at, s.difficulty_version, s.pp
    FROM scores s JOIN maps m ON m.id=s.map_id
    WHERE m.mode=0 AND m.md5=s.md5
      AND (m.ranked IN (1,2) OR EXISTS(SELECT 1 FROM whitelisted_sets w WHERE w.ruleset=s.ruleset AND w.set_id=m.set_id))
  ),
  latest_version AS (
    SELECT ruleset, user_id, generation, MAX(difficulty_version) AS difficulty_version
    FROM eligible_scores
    GROUP BY ruleset, user_id, generation
  ),
  ranked AS (
    SELECT e.ruleset, e.user_id, e.generation, e.difficulty_version, e.pp,
      ROW_NUMBER() OVER(PARTITION BY e.ruleset, e.user_id, e.generation ORDER BY e.pp DESC, e.played_at, e.map_id) AS position
    FROM eligible_scores e
    JOIN latest_version lv
      ON lv.ruleset=e.ruleset AND lv.user_id=e.user_id AND lv.generation=e.generation AND lv.difficulty_version=e.difficulty_version
  )
  SELECT r.ruleset, r.user_id, r.generation, r.difficulty_version, SUM(r.pp * w.weight) AS pp
  FROM ranked r JOIN weights w USING(position)
  GROUP BY r.ruleset, r.user_id, r.generation, r.difficulty_version;

UPDATE totals SET
  pp = COALESCE((SELECT c.pp FROM calculated_totals c
    WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation), 0),
  difficulty_version = COALESCE((SELECT c.difficulty_version FROM calculated_totals c
    WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation), 0);

DROP INDEX totals_rank;
CREATE INDEX totals_rank ON totals(ruleset, generation, difficulty_version DESC, pp DESC, user_id);

DROP TRIGGER whitelist_added;
CREATE TRIGGER whitelist_added AFTER INSERT ON whitelisted_sets BEGIN
  UPDATE totals SET
    pp=COALESCE((SELECT c.pp FROM calculated_totals c
      WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation),0),
    difficulty_version=COALESCE((SELECT c.difficulty_version FROM calculated_totals c
      WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation),0)
    WHERE ruleset=NEW.ruleset;
END;

DROP TRIGGER whitelist_removed;
CREATE TRIGGER whitelist_removed AFTER DELETE ON whitelisted_sets BEGIN
  UPDATE totals SET
    pp=COALESCE((SELECT c.pp FROM calculated_totals c
      WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation),0),
    difficulty_version=COALESCE((SELECT c.difficulty_version FROM calculated_totals c
      WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation),0)
    WHERE ruleset=OLD.ruleset;
END;

DROP TRIGGER map_changed;
CREATE TRIGGER map_changed AFTER UPDATE OF md5,mode,ranked,set_id ON maps
WHEN NEW.md5!=OLD.md5 OR NEW.mode!=OLD.mode OR NEW.ranked!=OLD.ranked OR NEW.set_id!=OLD.set_id BEGIN
  UPDATE totals SET
    pp=COALESCE((SELECT c.pp FROM calculated_totals c
      WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation),0),
    difficulty_version=COALESCE((SELECT c.difficulty_version FROM calculated_totals c
      WHERE c.ruleset=totals.ruleset AND c.user_id=totals.user_id AND c.generation=totals.generation),0)
    WHERE EXISTS(SELECT 1 FROM scores s WHERE s.map_id=NEW.id AND s.ruleset=totals.ruleset AND s.user_id=totals.user_id);
END;

DROP TRIGGER replay_score_updated;
CREATE TRIGGER replay_score_updated AFTER UPDATE ON scores BEGIN
  UPDATE replays SET state='deleting'
    WHERE ruleset=OLD.ruleset AND user_id=OLD.user_id AND generation=OLD.generation
      AND map_id=OLD.map_id AND score_id=OLD.score_id
      AND NOT (
        NEW.difficulty_version!=OLD.difficulty_version
        AND NEW.score_id=OLD.score_id AND NEW.md5=OLD.md5 AND NEW.played_at=OLD.played_at
        AND NEW.mods=OLD.mods AND NEW.rate=OLD.rate AND NEW.accuracy=OLD.accuracy
        AND NEW.combo=OLD.combo AND NEW.total_score=OLD.total_score
        AND NEW.activation=OLD.activation AND NEW.judgements=OLD.judgements
      );
  INSERT INTO replay_cleanup_users(ruleset,user_id) VALUES(NEW.ruleset,NEW.user_id)
    ON CONFLICT(ruleset,user_id) DO UPDATE SET revision=revision+1;
END;
