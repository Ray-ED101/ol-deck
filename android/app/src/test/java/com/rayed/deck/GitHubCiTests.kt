package com.rayed.deck

import com.rayed.deck.net.CiStatus
import com.rayed.deck.net.GitHubRepo
import com.rayed.deck.net.formatCiAge
import com.rayed.deck.net.githubCiUrl
import com.rayed.deck.net.parseGitHubRepo
import com.rayed.deck.net.parseLatestCiRun
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.time.Instant

class GitHubCiTests {

    @Test
    fun `a repository is a plain owner and repo`() {
        assertEquals(GitHubRepo("someone", "thing"), parseGitHubRepo("someone/thing"))
        assertEquals(GitHubRepo("Some-One1", "my.repo_2"), parseGitHubRepo(" Some-One1/my.repo_2 "))
        assertEquals("someone/thing", parseGitHubRepo("someone/thing").toString())
    }

    @Test
    fun `urls paths and guesses are rejected`() {
        listOf(
            "",
            "thing",
            "someone/thing/extra",
            "https://github.com/someone/thing",
            "github.com/someone/thing",
            "someone /thing",
            "someone/thing?tab=actions",
            "-someone/thing",
            "someone-/thing",
            "someone/thing.git",
            "someone/..",
            "someone/",
            "/thing",
        ).forEach { assertNull(it, parseGitHubRepo(it)) }
    }

    @Test
    fun `the one address asked for is encoded segment by segment`() {
        assertEquals(
            "https://api.github.com/repos/someone/thing/actions/runs?per_page=1",
            githubCiUrl(GitHubRepo("someone", "thing")),
        )
        // Validation never lets these through, and encoding still holds.
        assertEquals(
            "https://api.github.com/repos/a%20b/c%2Fd/actions/runs?per_page=1",
            githubCiUrl(GitHubRepo("a b", "c/d")),
        )
    }

    private fun runs(run: String) = """{"total_count": 1, "workflow_runs": [$run]}"""

    @Test
    fun `the latest successful run from a real shaped reply`() {
        val run = parseLatestCiRun(
            runs(
                """
                {
                  "id": 12345678901,
                  "name": "CI",
                  "head_branch": "main",
                  "status": "completed",
                  "conclusion": "success",
                  "created_at": "2026-12-13T10:00:00Z",
                  "run_started_at": "2026-12-13T10:01:00Z"
                }
                """.trimIndent(),
            ),
        )
        assertEquals(CiStatus.SUCCESS, run?.status)
        assertEquals("success", run?.label)
        assertEquals("main", run?.branch)
        assertEquals(Instant.parse("2026-12-13T10:01:00Z").toEpochMilli(), run?.startedAtMs)
    }

    @Test
    fun `running failure and the honest rest`() {
        fun bucket(status: String, conclusion: String) = parseLatestCiRun(
            runs(
                """{"head_branch": "dev", "status": "$status", "conclusion": $conclusion,
                    "created_at": "2026-12-13T10:00:00Z"}""",
            ),
        )
        assertEquals(CiStatus.RUNNING, bucket("in_progress", "null")?.status)
        assertEquals("in progress", bucket("in_progress", "null")?.label)
        assertEquals(CiStatus.RUNNING, bucket("queued", "null")?.status)
        assertEquals(CiStatus.FAILURE, bucket("completed", "\"failure\"")?.status)
        assertEquals(CiStatus.FAILURE, bucket("completed", "\"timed_out\"")?.status)
        // Cancelled is neither a pass nor a failure, and says so.
        assertEquals(CiStatus.OTHER, bucket("completed", "\"cancelled\"")?.status)
        assertEquals("cancelled", bucket("completed", "\"cancelled\"")?.label)
        assertEquals(CiStatus.OTHER, bucket("completed", "\"skipped\"")?.status)
    }

    @Test
    fun `no runs and broken replies are simply no answer`() {
        assertNull(parseLatestCiRun("""{"total_count": 0, "workflow_runs": []}"""))
        assertNull(parseLatestCiRun("""{"message": "Not Found"}"""))
        assertNull(parseLatestCiRun("not json"))
        assertNull(parseLatestCiRun(runs("""{"id": 1}""")))
        // A missing branch or stamp costs only that part of the line.
        val bare = parseLatestCiRun(
            runs("""{"status": "completed", "conclusion": "success"}"""),
        )
        assertEquals(CiStatus.SUCCESS, bare?.status)
        assertNull(bare?.branch)
        assertNull(bare?.startedAtMs)
    }

    @Test
    fun `ages read at a glance`() {
        val now = 1_000_000_000L
        assertEquals("just now", formatCiAge(now, now))
        assertEquals("just now", formatCiAge(now, now + 60_000L))
        assertEquals("5m ago", formatCiAge(now, now - 5 * 60_000L))
        assertEquals("2h ago", formatCiAge(now, now - 2 * 3_600_000L))
        assertEquals("3d ago", formatCiAge(now, now - 3 * 86_400_000L))
    }
}
