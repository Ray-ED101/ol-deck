package com.rayed.deck.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.material3.LocalTextStyle
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.NetworkRateUnit
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.parseHexColour
import com.rayed.deck.util.readableOnColour
import com.rayed.deck.util.readableTileText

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
    /**
     * Text on a card: the shipped white and greys for the deck, and a
     * tile's own chosen text (with its quieter steps) inside that tile.
     * Status colours never move; these are the ones a tile theme owns.
     */
    // Off-white, not glare: about 87% for the reading, 60% at the
    // quiet end of what must still be read small in landscape, and
    // [textDisabled] the 38% step for what is off. A tile's own
    // chosen text wins whole (forTile).
    val text: Color = Color(0xFFDEDEE3),
    val textSoft: Color = Color(0xFFB9B9C4),
    val textMuted: Color = Color(0xFF9A9AA6),
    val textDisabled: Color = Color(0xFF61616B),
    /** A tile chose its own background: no deck tint may paint over it. */
    val customCard: Boolean = false,
)

/**
 * One tile instance's tokens: the deck's, with whatever colours that
 * tile chose for itself. A chosen accent brings its own readable
 * on-accent and container, a chosen background a border and muted
 * surface derived from the text so a light card keeps its seams, and a
 * chosen text that cannot be read on the background is drawn black or
 * white instead (util/Customization.kt) while the stored choice stands.
 */
fun DeckTokens.forTile(config: TileConfig): DeckTokens {
    val chosenAccent = parseHexColour(config.themeAccent)
    val chosenBackground = parseHexColour(config.themeBackground)
    val chosenText = parseHexColour(config.themeText)
    if (chosenAccent == null && chosenBackground == null && chosenText == null) {
        return this
    }
    val tileAccent = chosenAccent?.let { Color(it) } ?: accent
    val tileCard = chosenBackground?.let { Color(it) } ?: card
    // The background the text must be read on, as ARGB: the chosen one,
    // or the deck card's own.
    val backgroundArgb = chosenBackground
        ?: (0xFF000000L or ((card.value shr 32).toLong() and 0xFFFFFFL))
    val drawnText = chosenText?.let { readableTileText(backgroundArgb, it) }
        ?: if (chosenBackground != null) {
            // A light card with the deck's white text would be blank;
            // the deck text goes through the same safeguard.
            readableTileText(chosenBackground, 0xFFFFFFFFL)
        } else {
            null
        }
    val tileText = drawnText?.let { Color(it) } ?: text
    return copy(
        accent = tileAccent,
        onAccent = chosenAccent?.let { Color(readableOnColour(it)) } ?: onAccent,
        accentIcon = if (chosenAccent != null) tileAccent else accentIcon,
        accentContainer = if (chosenAccent != null) {
            tileAccent.copy(alpha = 0.16f)
        } else {
            accentContainer
        },
        card = tileCard,
        cardBorder = if (chosenBackground != null) {
            tileText.copy(alpha = 0.12f)
        } else {
            cardBorder
        },
        surfaceMuted = if (chosenBackground != null) {
            tileText.copy(alpha = 0.12f)
        } else {
            surfaceMuted
        },
        text = tileText,
        textSoft = if (drawnText != null) tileText.copy(alpha = 0.84f) else textSoft,
        textMuted = if (drawnText != null) tileText.copy(alpha = 0.64f) else textMuted,
        textDisabled = if (drawnText != null) tileText.copy(alpha = 0.38f) else textDisabled,
        customCard = chosenBackground != null || customCard,
    )
}

val LocalDeckTokens = staticCompositionLocalOf { deckTokens(PanelSettings()) }

/**
 * The phone's own network-rate unit, provided at the app root so the
 * live panel, the phone editors and the tiles rendered for the PC
 * editor all read the one local choice. Never synced.
 */
val LocalNetworkRateUnit = staticCompositionLocalOf { NetworkRateUnit.MEGABITS }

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
    // Layered charcoal: elevation is lightness, never a shadow —
    // cards a clear step above the black page, dialogs and muted
    // surfaces a step above cards — with one alpha hairline border
    // that sits on any of them, and a real ring only for live states.
    // Soft dark lifts the whole stack; OLED minimal keeps the page
    // and cards near black with just enough step to read. A tile's
    // own chosen colours still win whole (forTile).
    val surfaces = when (settings.theme) {
        DeckThemeChoice.BLACK -> Surfaces(
            background = Color.Black,
            card = Color(0xFF1A1A21),
            cardBorder = Color.White.copy(alpha = 0.08f),
            dialog = Color(0xFF23232C),
            field = Color(0xFF111117),
            surfaceMuted = Color(0xFF26262F),
        )
        DeckThemeChoice.SOFT_DARK -> Surfaces(
            background = Color(0xFF17171D),
            card = Color(0xFF262630),
            cardBorder = Color.White.copy(alpha = 0.08f),
            dialog = Color(0xFF2D2D38),
            field = Color(0xFF1B1B22),
            surfaceMuted = Color(0xFF32323E),
        )
        DeckThemeChoice.OLED_MINIMAL -> Surfaces(
            background = Color.Black,
            card = Color(0xFF101014),
            cardBorder = Color.White.copy(alpha = 0.08f),
            dialog = Color(0xFF17171C),
            field = Color(0xFF050505),
            surfaceMuted = Color(0xFF1B1B21),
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
        // Rounded rectangles, not ovals: a 12dp card by default.
        // The user's corner choice still wins — sharp and round move
        // both together — and the inner radius is the outer less the
        // padding a control usually sits at, held to a floor, so a
        // nested corner never bulges past the one around it.
        cardRadius = when (settings.cardCorners) {
            CardCorners.SHARP -> 8.dp
            CardCorners.DEFAULT -> 12.dp
            CardCorners.ROUND -> 18.dp
        },
        innerRadius = when (settings.cardCorners) {
            CardCorners.SHARP -> 6.dp
            CardCorners.DEFAULT -> 8.dp
            CardCorners.ROUND -> 12.dp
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
        // Tabular figures everywhere: a live number changes its
        // digits, never its width, so columns and the text beside
        // them stand still between polls.
        LocalTextStyle provides TextStyle(fontFeatureSettings = "tnum"),
        LocalDeckTokens provides deckTokens(settings),
        LocalDensity provides Density(
            density.density,
            density.fontScale * settings.textSize.fontScale,
        ),
        content = content,
    )
}
