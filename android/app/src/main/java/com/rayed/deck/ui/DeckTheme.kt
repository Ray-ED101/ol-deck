package com.rayed.deck.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.readableOnColour

/**
 * The panel's design tokens: everything the customization pack can
 * change, resolved once from the settings and handed down the tree, so
 * no card decides colours or corners for itself. The fixed palette in
 * Components.kt keeps only what never changes — the connected green,
 * the error and destructive reds, text greys. The usage stress colours
 * are tokens here instead, because settings can choose them.
 *
 * [accentContainer] is the accent as a lit surface (a pending tile, a
 * chosen picker row) and [accentIcon] its drawn-icon tint; both keep
 * the shipped blue values exactly while blue is chosen. [onAccent] is
 * what stays readable on a filled accent, which is what makes a white
 * or orange accent usable for buttons and selected chips at all.
 */
data class DeckTokens(
    val accent: Color,
    val onAccent: Color,
    val accentIcon: Color,
    val accentContainer: Color,
    val background: Color,
    val card: Color,
    val cardBorder: Color,
    val dialog: Color,
    val field: Color,
    val surfaceMuted: Color,
    val cardRadius: Dp,
    val innerRadius: Dp,
    /** Usage stress only: high and critical, as settings chose them. */
    val warning: Color,
    val critical: Color,
)

val LocalDeckTokens = staticCompositionLocalOf { deckTokens(PanelSettings()) }

/** Settings resolved to tokens; the defaults are the shipped panel exactly. */
fun deckTokens(settings: PanelSettings): DeckTokens {
    // A custom accent from the PC editor wins over the preset, and
    // is never the shipped blue however close its hex: its icon and
    // container are its own, and what sits on it is computed for
    // contrast (util/Customization.kt). The presets keep the pairings
    // they shipped with.
    val customAccent = settings.customAccent
    val accent = Color(customAccent ?: settings.accent.argb)
    val blue = customAccent == null && settings.accent == AccentColour.BLUE
    // Black is the approved palette untouched; soft dark lifts the
    // whole stack a step, OLED minimal drops cards to near-black flat
    // with only a hairline saying where they end.
    val surfaces = when (settings.theme) {
        DeckThemeChoice.BLACK -> Surfaces(
            background = Color.Black,
            card = Color(0xFF121218),
            cardBorder = Color(0x1FFFFFFF),
            dialog = Color(0xFF16161C),
            field = Color(0xFF0A0A0E),
            surfaceMuted = Color(0xFF1C1C22),
        )
        DeckThemeChoice.SOFT_DARK -> Surfaces(
            background = Color(0xFF17171D),
            card = Color(0xFF23232C),
            cardBorder = Color(0xFF33333F),
            dialog = Color(0xFF262631),
            field = Color(0xFF1B1B22),
            surfaceMuted = Color(0xFF2C2C37),
        )
        DeckThemeChoice.OLED_MINIMAL -> Surfaces(
            background = Color.Black,
            card = Color(0xFF050505),
            cardBorder = Color(0xFF1D1D24),
            dialog = Color(0xFF0A0A0C),
            field = Color(0xFF050505),
            surfaceMuted = Color(0xFF141419),
        )
    }
    return DeckTokens(
        accent = accent,
        onAccent = if (customAccent != null) {
            Color(readableOnColour(customAccent))
        } else {
            when (settings.accent) {
                AccentColour.BLUE, AccentColour.PURPLE -> Color.White
                else -> Color.Black
            }
        },
        accentIcon = if (blue) Color(0xFF64B5FF) else accent,
        accentContainer = if (blue) Color(0xFF14202E) else accent.copy(alpha = 0.16f),
        background = surfaces.background,
        card = surfaces.card,
        cardBorder = surfaces.cardBorder,
        dialog = surfaces.dialog,
        field = surfaces.field,
        surfaceMuted = surfaces.surfaceMuted,
        // Default is the shipped 18dp card and 12dp inner controls;
        // sharp and round move both together so a card and what sits
        // in it never disagree.
        cardRadius = when (settings.cardCorners) {
            CardCorners.SHARP -> 8.dp
            CardCorners.DEFAULT -> 18.dp
            CardCorners.ROUND -> 26.dp
        },
        innerRadius = when (settings.cardCorners) {
            CardCorners.SHARP -> 6.dp
            CardCorners.DEFAULT -> 12.dp
            CardCorners.ROUND -> 16.dp
        },
        warning = Color(settings.warningColour),
        critical = Color(settings.criticalColour),
    )
}

private data class Surfaces(
    val background: Color,
    val card: Color,
    val cardBorder: Color,
    val dialog: Color,
    val field: Color,
    val surfaceMuted: Color,
)

/**
 * Tokens and text size for the whole app. Text size multiplies the
 * phone's own font scale rather than replacing it, so a system
 * accessibility setting still counts; layout sizes in dp are untouched,
 * which is why the steps stay modest (util/Customization.kt).
 */
@Composable
fun DeckAppearance(settings: PanelSettings, content: @Composable () -> Unit) {
    val density = LocalDensity.current
    CompositionLocalProvider(
        LocalDeckTokens provides deckTokens(settings),
        LocalDensity provides Density(
            density.density,
            density.fontScale * settings.textSize.fontScale,
        ),
        content = content,
    )
}
