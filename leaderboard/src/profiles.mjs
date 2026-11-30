import { hex, integer } from "./policy.mjs";
import { fail, json, stmt } from "./http.mjs";

// Reused by upload reservations/finalisation and retention across difficulty_version migrations.
// A missing replay never promotes rank 101 into the top-100 storage allowance.
export const topScoresSql = `SELECT s.*,m.set_id
  FROM scores s JOIN maps m ON m.id=s.map_id
  WHERE s.ruleset=?1 AND s.user_id=?2 AND s.generation=?3
    AND m.mode=0 AND m.md5=s.md5
    AND (m.ranked IN (1,2) OR EXISTS(SELECT 1 FROM whitelisted_sets w WHERE w.ruleset=s.ruleset AND w.set_id=m.set_id))
    AND NOT EXISTS(SELECT 1 FROM banned_users b WHERE b.user_id=s.user_id)
  ORDER BY s.difficulty_version DESC,s.pp DESC,s.played_at,s.map_id LIMIT ?4`;

// Profile reads match the player's latest eligible difficulty_version (same set summed into totals.pp).
const versionedTopScoresSql = `SELECT s.*,m.set_id
  FROM scores s JOIN maps m ON m.id=s.map_id
  WHERE s.ruleset=?1 AND s.user_id=?2 AND s.generation=?3 AND s.difficulty_version=?5
    AND m.mode=0 AND m.md5=s.md5
    AND (m.ranked IN (1,2) OR EXISTS(SELECT 1 FROM whitelisted_sets w WHERE w.ruleset=s.ruleset AND w.set_id=m.set_id))
    AND NOT EXISTS(SELECT 1 FROM banned_users b WHERE b.user_id=s.user_id)
  ORDER BY s.difficulty_version DESC,s.pp DESC,s.played_at,s.map_id LIMIT ?4`;

export function judgementStats(rule, blob) {
  const bytes = Uint8Array.from(blob);
  if (bytes.length % 4) fail(503, "Invalid stored judgement data");
  const view = new DataView(bytes.buffer);
  const judgements = Array.from({ length: bytes.length / 4 }, (_, i) => view.getUint32(i * 4, true));
  if (Array.isArray(rule.statLayout) && rule.statLayout.length > 0) {
    let missCount = null;
    const displayStats = rule.statLayout.map(col => {
      const value = (col.indices ?? []).reduce((sum, idx) => sum + (judgements[idx] ?? 0), 0);
      if (col.isMiss) missCount = (missCount ?? 0) + value;
      return {
        label: String(col.label ?? ""),
        value,
        tone: typeof col.tone === "string" ? col.tone : "neutral",
        description: typeof col.description === "string" ? col.description : "",
      };
    });
    return { judgements, missCount, statistics: null, displayStats };
  }
  if (rule.id === "fader" && judgements.length === 8) {
    return {
      judgements,
      missCount: judgements[5],
      statistics: {
        perfect: judgements[0], great: judgements[1], good: judgements[2], ok: judgements[3],
        meh: judgements[4], miss: judgements[5], checks: { hit: judgements[6], miss: judgements[7] },
      },
      displayStats: [
        { label: "PERF", value: judgements[0], tone: "blue", description: "Perfect hits" },
        { label: "GREAT", value: judgements[1], tone: "blue", description: "Great hits" },
        { label: "OK", value: judgements[2] + judgements[3], tone: "green", description: "Good and Ok hits" },
        { label: "MEH", value: judgements[4], tone: "yellow", description: "Meh hits" },
        { label: "MISS", value: judgements[5], tone: "red", description: "Missed notes" },
        { label: "BREAKS", value: judgements[7], tone: "orange", description: "Missed slide checks" },
      ],
    };
  }
  if (rule.id !== "sticks" || judgements.length !== 16)
    return { judgements, missCount: null, statistics: null, displayStats: null };
  const group = i => ({ great: judgements[i], ok: judgements[i + 1], meh: judgements[i + 2], miss: judgements[i + 3] });
  const missCount = judgements[3] + judgements[11];
  return {
    judgements,
    // A missed head records BOTH timing and angle misses. Count it only once.
    missCount,
    statistics: {
      timing: group(0), angle: group(4), click: group(8),
      tracking: { hit: judgements[12], miss: judgements[13] },
      tail: { hit: judgements[14], miss: judgements[15] },
    },
    displayStats: [
      { label: "GREAT", value: judgements[0] + judgements[8], tone: "blue", description: "Notes and clicks hit with a 300 for timing" },
      { label: "OK", value: judgements[1] + judgements[9], tone: "green", description: "Notes and clicks hit with a 100 for timing" },
      { label: "MEH", value: judgements[2] + judgements[10], tone: "yellow", description: "Notes and clicks hit with a 50 for timing" },
      { label: "MISS", value: missCount, tone: "red", description: "Notes and clicks missed" },
      { label: "BREAKS", value: judgements[13], tone: "orange", description: "Tracking checkpoints missed on sliders and holds" },
    ],
  };
}

export function scoreSummary(rule, row, rank) {
  return {
    rank, scoreId: hex(row.score_id), userId: row.user_id, beatmapId: row.map_id,
    beatmapSetId: row.set_id, sourceMd5: hex(row.md5), playedAt: row.played_at,
    generation: row.generation, difficultyVersion: row.difficulty_version,
    mods: row.mods, rate: row.rate, pp: row.pp,
    weightedPp: rank == null ? null : row.pp * 0.95 ** (rank - 1),
    starRating: row.star_rating ?? null,
    standardStarRating: row.standard_stars ?? null,
    accuracy: row.accuracy, maxCombo: row.combo, totalScore: row.total_score,
    activationThreshold: row.activation,
    title: row.title ?? null, artist: row.artist ?? null, difficulty: row.difficulty ?? null,
    ...judgementStats(rule, row.judgements),
  };
}

export const replayPath = (rule, userId, mapId, scoreId) =>
  `/v1/rulesets/${rule.id}/users/${userId}/scores/${mapId}/${scoreId}/replay`;

export async function getTopPlays(url, env, rule, userId, replayPolicy) {
  const offset = Number(url.searchParams.get("offset") ?? 0), limit = Number(url.searchParams.get("limit") ?? 50);
  if ([...url.searchParams.keys()].some(k => !["offset", "limit"].includes(k))
      || ["offset", "limit"].some(k => url.searchParams.getAll(k).length > 1)
      || !integer(offset, 0, 99) || !integer(limit, 1, 100))
    fail(400, "Invalid top-play page");
  const user = await stmt(env, `SELECT u.id,u.username,t.pp,t.difficulty_version AS total_version,
      (SELECT MAX(s.difficulty_version) FROM scores s JOIN maps m ON m.id=s.map_id
        WHERE s.ruleset=?1 AND s.user_id=u.id AND s.generation=?2 AND m.mode=0 AND m.md5=s.md5
          AND (m.ranked IN (1,2) OR EXISTS(SELECT 1 FROM whitelisted_sets w WHERE w.ruleset=s.ruleset AND w.set_id=m.set_id))) AS latest_version
    FROM users u
    LEFT JOIN totals t ON t.user_id=u.id AND t.ruleset=?1 AND t.generation=?2
    WHERE u.id=?3 AND NOT EXISTS(SELECT 1 FROM banned_users WHERE user_id=u.id)`,
    rule.id, rule.generation, userId).first();
  if (!user) fail(404, "Player not found");
  const playerVersion = user.latest_version ?? user.total_version ?? 0;
  // At most 100 indexed PBs at the player's latest difficulty_version. No upstream osu! requests.
  const rows = playerVersion > 0
    ? await stmt(env, `WITH best AS (${versionedTopScoresSql})
        SELECT best.*,d.title,d.artist,d.difficulty,d.standard_stars,r.bytes AS replay_bytes,r.sha256 AS replay_sha256
        FROM best LEFT JOIN map_details d ON d.map_id=best.map_id
        LEFT JOIN replays r ON r.ruleset=best.ruleset AND r.user_id=best.user_id
          AND r.generation=best.generation AND r.map_id=best.map_id AND r.score_id=best.score_id AND r.state='ready'
        ORDER BY best.pp DESC,best.played_at,best.map_id`, rule.id, userId, rule.generation, 100, playerVersion).all()
    : { results: [] };
  const entries = rows.results.slice(offset, Math.min(100, offset + limit)).map((row, i) => {
    const rank = offset + i + 1, eligible = rule.replaysEnabled && rank <= replayPolicy.retainedPerPlayer && !!env.REPLAYS;
    return { ...scoreSummary(rule, row, rank), replay: {
      eligible, available: eligible && row.replay_bytes != null,
      bytes: eligible ? row.replay_bytes ?? null : null, sha256: eligible ? row.replay_sha256 ?? null : null,
      downloadPath: eligible && row.replay_bytes != null ? replayPath(rule, userId, row.map_id, hex(row.score_id)) : null,
    } };
  });
  return json({
    ruleset: rule.id, name: rule.name, generation: rule.generation, ppVersion: rule.ppVersion, difficultyVersion: rule.difficultyVersion,
    player: {
      userId, username: user.username, pp: user.pp ?? 0,
      difficultyVersion: playerVersion,
      isCurrentVersion: playerVersion === 0 || playerVersion === rule.difficultyVersion,
    },
    total: rows.results.length, offset, entries,
    nextOffset: offset + entries.length < rows.results.length ? offset + entries.length : null,
  });
}
