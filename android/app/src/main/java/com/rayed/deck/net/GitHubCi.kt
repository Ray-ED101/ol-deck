package com.rayed.deck.net

import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.time.Instant
import java.time.format.DateTimeParseException

/**
 * The optional GitHub CI line: one public repository the user typed into
 * settings, its latest Actions run, and nothing else. Blank by default,
 * no repository built in, no sign-in and no token, so only public runs
 * can ever show. The phone asks GitHub directly over HTTPS at most every
 * [GITHUB_CI_INTERVAL_MS]; the paired PC and its token are not involved.
 * Any failure — offline, rate-limited, renamed, private, malformed — is
 * simply no new answer, and the panel carries on without it.
 */
const val GITHUB_CI_INTERVAL_MS = 5L * 60L * 1_000L

/** One latest-run reply is small; past this it is not read. */
const val MAX_GITHUB_CI_BYTES = 512 * 1_024

/** A validated public repository, as "owner/repo". */
data class GitHubRepo(val owner: String, val repo: String) {
    override fun toString(): String = "$owner/$repo"
}

// GitHub's own shapes, kept plain: an owner of letters, digits and inner
// hyphens, and a repository of letters, digits, dots, hyphens and
// underscores. A pasted URL, a path, spaces or a query are rejected
// rather than guessed at, exactly like the pairing address boxes.
private val GITHUB_OWNER = Regex("[A-Za-z0-9]([A-Za-z0-9-]{0,37}[A-Za-z0-9])?")
private val GITHUB_REPO = Regex("[A-Za-z0-9._-]{1,100}")

/** "owner/repo" as a repository, or null when it is not exactly that. */
fun parseGitHubRepo(input: String): GitHubRepo? {
    val parts = input.trim().split("/")
    if (parts.size != 2) return null
    val (owner, repo) = parts
    if (!GITHUB_OWNER.matches(owner) || !GITHUB_REPO.matches(repo)) return null
    if (repo == "." || repo == ".." || repo.endsWith(".git", ignoreCase = true)) return null
    return GitHubRepo(owner, repo)
}

/** How the latest run stands, in the panel's four honest buckets. */
enum class CiStatus { SUCCESS, FAILURE, RUNNING, OTHER }

/** The latest run, only the fields the Clock card line shows. */
data class CiRun(
    val status: CiStatus,
    /** GitHub's own word for it ("success", "in progress", "cancelled"). */
    val label: String,
    val branch: String?,
    val startedAtMs: Long?,
)

/**
 * The first (latest) run in an Actions runs reply, or null when the
 * repository has no runs or the reply is not that shape. Unknown statuses
 * and conclusions stay visible as their own word rather than being
 * dressed up as a pass or a failure.
 */
fun parseLatestCiRun(body: String): CiRun? {
    return try {
        val runs = JSONObject(body).optJSONArray("workflow_runs") ?: return null
        if (runs.length() == 0) return null
        val run = runs.optJSONObject(0) ?: return null
        val status = (run.opt("status") as? String).orEmpty()
        val conclusion = run.opt("conclusion") as? String
        val (bucket, label) = when {
            status in RUNNING_STATUSES -> CiStatus.RUNNING to status.replace('_', ' ')
            conclusion == "success" -> CiStatus.SUCCESS to "success"
            conclusion in FAILURE_CONCLUSIONS -> CiStatus.FAILURE to conclusion.orEmpty()
                .replace('_', ' ')
            !conclusion.isNullOrBlank() -> CiStatus.OTHER to conclusion.replace('_', ' ')
            status.isNotBlank() -> CiStatus.OTHER to status.replace('_', ' ')
            else -> return null
        }
        CiRun(
            status = bucket,
            label = label,
            branch = (run.opt("head_branch") as? String)
                ?.filter { !it.isISOControl() }?.trim()?.take(80)?.takeIf { it.isNotEmpty() },
            startedAtMs = parseGitHubInstant(
                (run.opt("run_started_at") as? String) ?: (run.opt("created_at") as? String),
            ),
        )
    } catch (_: JSONException) {
        null
    }
}

private val RUNNING_STATUSES =
    setOf("queued", "in_progress", "waiting", "requested", "pending")
private val FAILURE_CONCLUSIONS =
    setOf("failure", "timed_out", "startup_failure", "action_required")

private fun parseGitHubInstant(raw: String?): Long? = try {
    raw?.let { Instant.parse(it).toEpochMilli() }
} catch (_: DateTimeParseException) {
    null
}

/** "just now", "5m ago", "2h ago", "3d ago"; a future stamp is just now. */
fun formatCiAge(nowMs: Long, startedAtMs: Long): String {
    val elapsed = (nowMs - startedAtMs).coerceAtLeast(0L)
    val minutes = elapsed / 60_000L
    val hours = minutes / 60L
    val days = hours / 24L
    return when {
        minutes < 1L -> "just now"
        hours < 1L -> "${minutes}m ago"
        days < 1L -> "${hours}h ago"
        else -> "${days}d ago"
    }
}

/**
 * The one GitHub address this app can ask for, built only from a
 * validated repository with each segment URL-encoded regardless.
 */
fun githubCiUrl(repo: GitHubRepo): String =
    "https://api.github.com/repos/${encodeSegment(repo.owner)}/" +
        "${encodeSegment(repo.repo)}/actions/runs?per_page=1"

private fun encodeSegment(segment: String): String =
    URLEncoder.encode(segment, Charsets.UTF_8.name()).replace("+", "%20")

/**
 * The latest run, or null for every failure alike: offline, a timeout,
 * 403 rate limiting, 404, an oversized or malformed reply. The caller
 * keeps its last answer or shows nothing; a CI line must never be able
 * to break the panel. Blocking; the UI runs it on an IO dispatcher.
 */
fun fetchLatestCiRun(repo: GitHubRepo): CiRun? {
    val connection = try {
        (URL(githubCiUrl(repo)).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            connectTimeout = 4_000
            readTimeout = 4_000
            useCaches = false
            setRequestProperty("Accept", "application/vnd.github+json")
            // GitHub asks every caller to name itself; no token rides along.
            setRequestProperty("User-Agent", "ol-deck")
        }
    } catch (_: IOException) {
        return null
    }
    return try {
        if (connection.responseCode != 200) {
            null
        } else {
            connection.inputStream.use { readCapped(it, MAX_GITHUB_CI_BYTES) }
                ?.toString(Charsets.UTF_8)
                ?.let(::parseLatestCiRun)
        }
    } catch (_: IOException) {
        null
    } finally {
        connection.disconnect()
    }
}
