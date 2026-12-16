package com.rayed.deck

import com.rayed.deck.util.GridRect
import com.rayed.deck.util.MoveResult
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.TileSizeResult
import com.rayed.deck.util.applyTileSize
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.moveTile
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * v0.7.7 layout geometry: one big tile swapping with several small
 * ones, and a typed tile size. Every case here is the PC tests' own
 * geometry, rectangle for rectangle, so the two engines agreeing is
 * tested rather than assumed.
 */
class ClusterSwapTileSizeTests {

    private fun note(id: String, column: Int, row: Int, width: Int, height: Int) =
        PanelTile(id, TileKind.NOTE, GridRect(column, row, width, height), TileConfig(note = id))

    /** A swap, with every card's shape and the whole page checked. */
    private fun swapped(page: PageLayout, id: String, proposed: GridRect): MoveResult.Swapped {
        val result = moveTile(page, id, proposed)
        assertTrue("$id to $proposed: $result", result is MoveResult.Swapped)
        result as MoveResult.Swapped
        page.tiles.forEach { before ->
            val after = result.layout.tile(before.id)!!
            assertEquals(
                "${before.id} kept its size and config",
                Triple(before.rect.width, before.rect.height, before.config),
                Triple(after.rect.width, after.rect.height, after.config),
            )
            assertTrue(after.rect.insideGrid())
        }
        result.layout.tiles.withIndex().forEach { (index, tile) ->
            assertTrue(
                "${tile.id} overlaps nobody",
                result.layout.tiles.drop(index + 1).none { it.rect.overlaps(tile.rect) },
            )
        }
        assertEquals(result.clusterIds.first(), result.otherId)
        return result
    }

    @Test
    fun `an exact two tile cluster trades whole, duplicates and all`() {
        // Every tile is a note: the ids tell the duplicates apart, and
        // each keeps its own words. Empty room below means the two
        // cards alone could have shuffled somewhere; a drag covering
        // both small tiles whole means the cluster, plainly.
        val page = PageLayout(
            listOf(
                note("big", 0, 0, 24, 12),
                note("a", 24, 0, 12, 12),
                note("b", 36, 0, 12, 12),
            ),
        )
        val result = swapped(page, "big", GridRect(24, 0, 24, 12))
        assertFalse(result.reflowed)
        assertEquals(listOf("a", "b"), result.clusterIds)
        assertEquals(GridRect(24, 0, 24, 12), result.layout.tile("big")?.rect)
        assertEquals(GridRect(0, 0, 12, 12), result.layout.tile("a")?.rect)
        assertEquals(GridRect(12, 0, 12, 12), result.layout.tile("b")?.rect)
    }

    @Test
    fun `exact three and four tile clusters, the four at the grid edges`() {
        val three = PageLayout(
            listOf(
                note("big", 0, 0, 24, 16),
                note("a", 24, 0, 12, 8),
                note("b", 36, 0, 12, 8),
                note("c", 24, 8, 24, 8),
            ),
        )
        val traded = swapped(three, "big", GridRect(24, 0, 24, 16))
        assertEquals(listOf("a", "b", "c"), traded.clusterIds)
        assertEquals(GridRect(24, 0, 24, 16), traded.layout.tile("big")?.rect)
        assertEquals(GridRect(0, 0, 12, 8), traded.layout.tile("a")?.rect)
        assertEquals(GridRect(12, 0, 12, 8), traded.layout.tile("b")?.rect)
        assertEquals(GridRect(0, 8, 24, 8), traded.layout.tile("c")?.rect)

        // The big tile in the bottom right corner, the four small ones
        // in the top left: each side lands flush with its new edges.
        val four = PageLayout(
            listOf(
                note("big", 32, 8, 16, 16),
                note("a", 0, 0, 8, 8),
                note("b", 8, 0, 8, 8),
                note("c", 0, 8, 8, 8),
                note("d", 8, 8, 8, 8),
            ),
        )
        val corner = swapped(four, "big", GridRect(0, 0, 16, 16))
        assertEquals(listOf("a", "b", "c", "d"), corner.clusterIds)
        assertEquals(GridRect(0, 0, 16, 16), corner.layout.tile("big")?.rect)
        assertEquals(GridRect(32, 8, 8, 8), corner.layout.tile("a")?.rect)
        assertEquals(GridRect(40, 8, 8, 8), corner.layout.tile("b")?.rect)
        assertEquals(GridRect(32, 16, 8, 8), corner.layout.tile("c")?.rect)
        assertEquals(GridRect(40, 16, 8, 8), corner.layout.tile("d")?.rect)
    }

    @Test
    fun `gaps inside a rigid cluster are preserved, not compacted`() {
        val page = PageLayout(
            listOf(
                note("big", 0, 12, 24, 12),
                note("a", 24, 0, 8, 8),
                note("b", 40, 4, 8, 8),
            ),
        )
        val result = swapped(page, "big", GridRect(24, 0, 24, 12))
        assertEquals(listOf("a", "b"), result.clusterIds)
        assertEquals(GridRect(24, 0, 24, 12), result.layout.tile("big")?.rect)
        // The same eight-cell gap across and four down as they had.
        assertEquals(GridRect(0, 12, 8, 8), result.layout.tile("a")?.rect)
        assertEquals(GridRect(16, 16, 8, 8), result.layout.tile("b")?.rect)
    }

    @Test
    fun `a cluster too spread out to move rigidly is repacked`() {
        // The drag covers exactly half of each small tile, which is
        // enough; their bounding box is 24 wide against the big tile's
        // 16, so only a pack inside the old rectangle can hold them.
        val page = PageLayout(
            listOf(
                note("big", 0, 0, 16, 16),
                note("a", 24, 0, 8, 8),
                note("b", 40, 0, 8, 8),
            ),
        )
        val result = swapped(page, "big", GridRect(28, 0, 16, 16))
        assertEquals(listOf("a", "b"), result.clusterIds)
        assertEquals(GridRect(24, 0, 16, 16), result.layout.tile("big")?.rect)
        assertEquals(GridRect(0, 0, 8, 8), result.layout.tile("a")?.rect)
        assertEquals(GridRect(8, 0, 8, 8), result.layout.tile("b")?.rect)
    }

    @Test
    fun `the pack backtracks when a greedy first fit strands a tile`() {
        // Reading order a, b, c, and the cluster's box is taller than
        // the big tile. A greedy pack puts b beside a and then c, at
        // 16 by 12, fits nowhere; backtracking stacks b under a.
        val page = PageLayout(
            listOf(
                note("big", 0, 8, 24, 16),
                note("a", 24, 0, 8, 8),
                note("b", 40, 0, 8, 8),
                note("c", 24, 8, 16, 12),
            ),
        )
        val result = swapped(page, "big", GridRect(24, 0, 24, 16))
        assertEquals(listOf("a", "b", "c"), result.clusterIds)
        assertEquals(GridRect(24, 0, 24, 16), result.layout.tile("big")?.rect)
        assertEquals(GridRect(0, 8, 8, 8), result.layout.tile("a")?.rect)
        assertEquals(GridRect(0, 16, 8, 8), result.layout.tile("b")?.rect)
        assertEquals(GridRect(8, 8, 16, 12), result.layout.tile("c")?.rect)
    }

    @Test
    fun `a neighbour only glancingly covered is not swallowed`() {
        // The drag covers a third of n, all of a and most of b: the
        // cluster is a and b, and n does not move a cell.
        val page = PageLayout(
            listOf(
                note("big", 0, 12, 24, 12),
                note("n", 12, 0, 12, 12),
                note("a", 24, 0, 12, 12),
                note("b", 36, 0, 12, 12),
            ),
        )
        val result = swapped(page, "big", GridRect(20, 0, 24, 12))
        assertEquals(listOf("a", "b"), result.clusterIds)
        assertEquals(page.tile("n"), result.layout.tile("n"))
        assertEquals(GridRect(24, 0, 24, 12), result.layout.tile("big")?.rect)
        assertEquals(GridRect(0, 12, 12, 12), result.layout.tile("a")?.rect)
        assertEquals(GridRect(12, 12, 12, 12), result.layout.tile("b")?.rect)
    }

    @Test
    fun `impossible cluster shapes on a full page are refused whole`() {
        // A 16 by 8 and an 8 by 16 are the big tile's exact area and
        // still no shape a 16 by 16 rectangle can hold.
        val shape = PageLayout(
            listOf(
                note("big", 0, 0, 16, 16),
                note("low", 0, 16, 16, 8),
                note("a", 16, 0, 16, 8),
                note("d", 16, 8, 16, 16),
                note("b", 32, 0, 8, 16),
                note("c", 40, 0, 8, 16),
                note("e", 32, 16, 16, 8),
            ),
        )
        assertTrue(moveTile(shape, "big", GridRect(24, 0, 16, 16)) is MoveResult.Invalid)
        // And three tiles of more area than the old rectangle has.
        val area = PageLayout(
            listOf(
                note("big", 0, 0, 16, 16),
                note("low", 0, 16, 16, 8),
                note("a", 16, 0, 16, 8),
                note("d", 16, 8, 16, 8),
                note("b", 32, 0, 8, 16),
                note("c", 40, 0, 8, 16),
                note("e", 16, 16, 32, 8),
            ),
        )
        assertTrue(moveTile(area, "big", GridRect(24, 0, 16, 16)) is MoveResult.Invalid)
    }

    @Test
    fun `the shipped cpu history now trades with the two cards under it`() {
        // This drag was an honest snap-back before cluster swaps: no
        // two-card placement and no band on the full System page. The
        // two cards under it fit its old rectangle rigidly, and it
        // takes the bottom, with Memory and Top processes untouched.
        val system = defaultPanelLayouts().system
        val result = swapped(system, "system.cpu-history", GridRect(0, 11, 32, 13))
        assertFalse(result.reflowed)
        assertEquals(listOf("system.storage", "system.network"), result.clusterIds)
        assertEquals(GridRect(0, 11, 32, 13), result.layout.tile("system.cpu-history")?.rect)
        assertEquals(GridRect(0, 0, 18, 11), result.layout.tile("system.storage")?.rect)
        assertEquals(GridRect(18, 0, 14, 11), result.layout.tile("system.network")?.rect)
        assertEquals(system.tile("system.memory"), result.layout.tile("system.memory"))
        assertEquals(system.tile("system.processes"), result.layout.tile("system.processes"))
    }

    @Test
    fun `an ordinary swap and the band reflow are exactly what they were`() {
        val home = defaultPanelLayouts().home
        val two = swapped(home, "home.clock", GridRect(14, 0, 14, 13))
        assertFalse(two.reflowed)
        assertEquals(listOf("home.cpu"), two.clusterIds)
        assertEquals(GridRect(11, 0, 14, 13), two.layout.tile("home.clock")?.rect)
        assertEquals(GridRect(0, 0, 11, 13), two.layout.tile("home.cpu")?.rect)

        // Media across the shipped bottom row covers Shortcuts and
        // Volume whole, and still reflows the band it always did —
        // Volume first, then Shortcuts — rather than trading as a
        // cluster in the other order.
        val band = swapped(home, "home.media", GridRect(23, 13, 25, 11))
        assertTrue(band.reflowed)
        assertEquals(listOf("home.volume"), band.clusterIds)
        assertEquals(GridRect(23, 13, 25, 11), band.layout.tile("home.media")?.rect)
        assertEquals(GridRect(0, 13, 12, 11), band.layout.tile("home.volume")?.rect)
        assertEquals(GridRect(12, 13, 11, 11), band.layout.tile("home.shortcuts")?.rect)
    }

    private val sizePage = PageLayout(
        listOf(
            PanelTile("clock", TileKind.CLOCK, GridRect(0, 0, 14, 13)),
            note("n", 20, 0, 8, 8),
        ),
    )

    private fun refused(page: PageLayout, id: String, width: String, height: String): String {
        val result = applyTileSize(page, id, width, height)
        assertTrue("$width x $height: $result", result is TileSizeResult.Refused)
        return (result as TileSizeResult.Refused).message
    }

    @Test
    fun `a typed size applies exactly, an exact fit included`() {
        val valid = applyTileSize(sizePage, "clock", " 016 ", "10")
        assertTrue(valid is TileSizeResult.Applied)
        val layout = (valid as TileSizeResult.Applied).layout
        assertEquals(GridRect(0, 0, 16, 10), layout.tile("clock")?.rect)
        assertEquals(sizePage.tile("n"), layout.tile("n"))
        // Flush with the neighbour and the bottom of the page is a fit,
        // not an overlap; the size it already has applies too.
        val exact = applyTileSize(sizePage, "clock", "20", "24")
        assertEquals(
            GridRect(0, 0, 20, 24),
            (exact as TileSizeResult.Applied).layout.tile("clock")?.rect,
        )
        assertEquals(
            sizePage,
            (applyTileSize(sizePage, "clock", "14", "13") as TileSizeResult.Applied).layout,
        )
    }

    @Test
    fun `a typed size below the minimum or past the page is refused, never clamped`() {
        // The Clock's minimum is 10 by 8, said in the refusal.
        assertTrue(refused(sizePage, "clock", "9", "13").contains("10 × 8"))
        assertTrue(refused(sizePage, "clock", "14", "7").contains("10 × 8"))
        assertTrue(refused(sizePage, "clock", "0", "13").contains("10 × 8"))
        // Wider than the page, and a field full of digits, alike.
        assertTrue(refused(sizePage, "clock", "49", "13").contains("48 × 24"))
        assertTrue(refused(sizePage, "clock", "999999999999", "13").contains("48 × 24"))
        // A tile in the bottom right corner: one cell either way is out.
        val corner = PageLayout(listOf(note("a", 36, 16, 12, 8)))
        assertTrue(refused(corner, "a", "13", "8").contains("48 × 24"))
        assertTrue(refused(corner, "a", "12", "9").contains("48 × 24"))
    }

    @Test
    fun `a typed size over a neighbour or not a number is refused whole`() {
        assertTrue(refused(sizePage, "clock", "21", "13").contains("neighbouring"))
        listOf("", " ", "12.5", "-12", "+12", "wide", "12a", "1 2").forEach { text ->
            assertTrue(refused(sizePage, "clock", text, "13").contains("whole numbers"))
            assertTrue(refused(sizePage, "clock", "14", text).contains("whole numbers"))
        }
        assertTrue(refused(sizePage, "ghost", "14", "13").contains("no longer"))
        // Every refusal above handed back no layout at all; the page
        // the editor still holds is the one it started with.
        assertEquals(GridRect(0, 0, 14, 13), sizePage.tile("clock")?.rect)
    }
}
