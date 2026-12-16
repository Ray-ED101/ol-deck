package com.rayed.deck

import com.rayed.deck.util.GridRect
import com.rayed.deck.util.MIXER_CHANNEL_GAP_DP
import com.rayed.deck.util.MIXER_DIVIDER_SPACE_DP
import com.rayed.deck.util.MIXER_MIN_CHANNEL_DP
import com.rayed.deck.util.MixerChannels
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.editorSampleState
import com.rayed.deck.util.mixerChannels
import com.rayed.deck.util.mixerPage
import com.rayed.deck.util.mixerPreferredChannel
import com.rayed.deck.util.tileContentScale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * The mixer's four app sliders a page.
 *
 * The geometry is the phone this panel was sized on, spelled out so
 * the counts are the card's and not a formula's opinion of itself:
 * 2520px at 420dpi is 960dp, the panel pads 18dp a side
 * (ui/App.kt), the 48-column grid carries one 10dp seam in each
 * cell's pitch (ui/PanelGrid.kt), and a card pads 14dp a side
 * (ui/Components.kt). The scale is the tile's real content scale,
 * because a tall tile growing its channels is exactly how the old
 * fixed width lost a slider.
 */
class MixerPagingTests {

    private fun innerWidth(cells: Int): Float {
        val pitch = (960f - 36f + 10f) / 48f
        return pitch * cells - 10f - 28f
    }

    private fun onPhone(width: Int, height: Int): MixerChannels =
        mixerChannels(
            innerWidth(width),
            mixerPreferredChannel(
                tileContentScale(TileKind.APP_VOLUME, GridRect(0, 0, width, height)),
            ),
        )

    @Test
    fun `four app sliders a page at the sizes that used to show three`() {
        // The minimum first-fit falls back to, sizes narrower than
        // the default at its height, and the default made taller:
        // every one of these held three fixed-width app channels.
        for ((width, height) in listOf(
            14 to 10, 15 to 10, 14 to 13, 16 to 13, 17 to 13,
            20 to 16, 20 to 20, 20 to 24, 24 to 24,
        )) {
            assertEquals("$width x $height", 4, onPhone(width, height).appsPerPage)
        }
        // The tall narrow tiles that fell to two.
        for ((width, height) in listOf(14 to 16, 14 to 24, 15 to 20, 17 to 24)) {
            assertEquals("$width x $height", 4, onPhone(width, height).appsPerPage)
        }
        // The default keeps its four, with the old edge slack shared
        // out instead of standing empty: 58dp channels become these.
        val default = onPhone(20, 13)
        assertEquals(4, default.appsPerPage)
        assertEquals(65.23f, default.channelWidth, 0.01f)
    }

    @Test
    fun `the minimum tile fits four usable channels and master`() {
        // 14 cells is 234.4dp inside the card at any height. Each
        // of the five channels gets this much: the 32dp mute switch
        // with room either side, the fader's 20dp thumb, a whole
        // level, and a name that ellipsises (ui/GpuAndMixerCards.kt).
        for (height in listOf(10, 13, 16, 24)) {
            val channels = onPhone(14, height)
            assertEquals(4, channels.appsPerPage)
            assertEquals(41.88f, channels.channelWidth, 0.01f)
            assertTrue(channels.channelWidth > MIXER_MIN_CHANNEL_DP)
        }
    }

    @Test
    fun `every tile the grid allows holds at least four and fills its card`() {
        for (width in 14..48) {
            for (height in 10..24) {
                val channels = onPhone(width, height)
                assertTrue("$width x $height", channels.appsPerPage >= 4)
                assertTrue("$width x $height", channels.channelWidth >= 41.8f)
                // Master, the divider, the apps and the gaps between
                // them are the whole inner width: no slack, no spill.
                val drawn = channels.channelWidth * (channels.appsPerPage + 1) +
                    (channels.appsPerPage - 1) * MIXER_CHANNEL_GAP_DP +
                    MIXER_DIVIDER_SPACE_DP * 2f + 1f
                assertEquals("$width x $height", innerWidth(width), drawn, 0.01f)
            }
        }
    }

    @Test
    fun `a wider tile adds a slider only when a comfortable one fits`() {
        // Room for a fifth channel at the preferred width, and one
        // dp short of it: the faders widen first.
        assertEquals(5, mixerChannels(377f, 58f).appsPerPage)
        assertEquals(58f, mixerChannels(377f, 58f).channelWidth, 0.01f)
        assertEquals(4, mixerChannels(376f, 58f).appsPerPage)
        assertEquals(70.2f, mixerChannels(376f, 58f).channelWidth, 0.01f)

        val wide = onPhone(24, 13)
        assertEquals(5, wide.appsPerPage)
        assertEquals(66.67f, wide.channelWidth, 0.01f)
        // A whole page of mixer, at the default's height and full
        // height: more sliders, never thinner ones for the sake of it.
        assertEquals(9, onPhone(48, 13).appsPerPage)
        assertEquals(85.1f, onPhone(48, 13).channelWidth, 0.01f)
        assertEquals(8, onPhone(48, 24).appsPerPage)
        assertEquals(95f, onPhone(48, 24).channelWidth, 0.01f)
    }

    @Test
    fun `room too narrow for four usable channels shows fewer whole ones`() {
        // Four apps and Master at exactly the usable floor, then a
        // dp less: a channel is given up before a mute switch clips.
        assertEquals(4, mixerChannels(205f, 58f).appsPerPage)
        assertEquals(MIXER_MIN_CHANNEL_DP, mixerChannels(205f, 58f).channelWidth, 0.01f)
        assertEquals(3, mixerChannels(204f, 58f).appsPerPage)
        assertEquals(1, mixerChannels(100f, 58f).appsPerPage)
        // Degenerate room still answers a channel, never a blank card.
        assertEquals(1, mixerChannels(0f, 58f).appsPerPage)
        assertEquals(0f, mixerChannels(0f, 58f).channelWidth, 0.01f)
        assertEquals(1, mixerChannels(100f, 0f).appsPerPage)
    }

    @Test
    fun `pages of four slice whole and survive apps closing`() {
        val first = mixerPage(total = 6, perPage = 4, requested = 0)
        assertEquals(2, first.pageCount)
        assertEquals(0, first.start)
        assertEquals(4, first.endExclusive)
        val last = mixerPage(total = 6, perPage = 4, requested = 1)
        assertEquals(4, last.start)
        assertEquals(6, last.endExclusive)
        // The two apps on the last page close: back to the one real
        // page, never a blank one with a strip pointing nowhere.
        assertEquals(0, mixerPage(total = 4, perPage = 4, requested = 1).page)
        assertEquals(1, mixerPage(total = 4, perPage = 4, requested = 1).pageCount)
        assertEquals(2, mixerPage(total = 9, perPage = 4, requested = 99).page)
        val seen = (0 until 3).flatMap { page ->
            val slice = mixerPage(9, 4, page)
            (slice.start until slice.endExclusive).toList()
        }
        assertEquals((0 until 9).toList(), seen)
    }

    @Test
    fun `the editor sample shows a full page and its paging strip`() {
        val sessions = editorSampleState(null).appAudio!!.sessions
        assertEquals(6, sessions.size)
        // Four a page, and five on a wider tile, both leave a second
        // page, so the strip is there to arrange in either editor.
        assertEquals(2, mixerPage(sessions.size, 4, 0).pageCount)
        assertEquals(2, mixerPage(sessions.size, 5, 0).pageCount)
    }
}
