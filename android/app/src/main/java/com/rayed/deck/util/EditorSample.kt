package com.rayed.deck.util

import com.rayed.deck.model.Actions
import com.rayed.deck.model.WindowsControlState
import com.rayed.deck.model.DisplayState
import com.rayed.deck.model.AudioDevicesState
import com.rayed.deck.model.AudioDeviceState
import com.rayed.deck.model.AppAudioSession
import com.rayed.deck.model.AppAudioState
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.DiskState
import com.rayed.deck.model.GpuState
import com.rayed.deck.model.MediaSelectionMode
import com.rayed.deck.model.MediaSessionState
import com.rayed.deck.model.MediaSessionsState
import com.rayed.deck.model.MediaState
import com.rayed.deck.model.MemoryState
import com.rayed.deck.model.NetworkState
import com.rayed.deck.model.ProcessRankings
import com.rayed.deck.model.ProcessState
import com.rayed.deck.model.VolumeState

/**
 * The editors' static sample report (v0.7.2).
 *
 * The user asked for tiles that are not live in the editor, just
 * static and looking like what the phone will show, with every
 * element that will be seen visible and editable. A frozen real
 * report cannot promise that: a GPU the PC is not reporting, nothing
 * playing, an empty history, a quiet mixer or a PC that is away all
 * hid the very elements being arranged. So both phone editors draw
 * the panel's own tile composables over this one sample instead.
 * It is editor-only — the live panel never sees it, the editor's
 * callbacks are all no-ops (ui/App.kt), and the editors say the data
 * is a sample — so no sample number can be mistaken for, or sent as,
 * a measurement. Only identity carries over from a real report: the
 * PC's name and its real drives, so a drive tile still names a drive
 * that exists.
 */
fun editorSampleState(real: DeckState?): DeckState {
    val processes = listOf(
        ProcessState("Browser", 18.4, 1_900_000_000L, gpuPercent = 12.0),
        ProcessState("Editor", 11.2, 1_200_000_000L, gpuPercent = 4.0),
        ProcessState("Game", 8.6, 2_600_000_000L, gpuPercent = 46.0),
        ProcessState("Music", 3.1, 420_000_000L, gpuPercent = 1.0),
        ProcessState("Chat", 1.8, 380_000_000L, gpuPercent = 0.5),
        ProcessState("Notes", 0.9, 210_000_000L, gpuPercent = 0.2),
    )
    return DeckState(
        hostName = real?.hostName?.takeIf { it.isNotBlank() } ?: "PC",
        uptimeSeconds = 26_460L,
        cpuPercent = 42.0,
        cpuHistory = listOf(
            // A representative spread on the honest 0-100 scale, so
            // the graph uses its height; the live scale never moves.
            18.0, 26.0, 22.0, 38.0, 56.0, 44.0, 34.0, 58.0, 72.0, 60.0,
            46.0, 36.0, 48.0, 64.0, 52.0, 42.0, 38.0, 47.0, 42.0,
        ),
        memory = MemoryState(totalBytes = 17_179_869_184L, usedBytes = 10_737_418_240L),
        network = NetworkState(
            downBytesPerSecond = 6_250_000.0,
            upBytesPerSecond = 1_250_000.0,
            historyDownBytesPerSecond = listOf(
                1_200_000.0, 2_400_000.0, 1_800_000.0, 4_200_000.0, 3_400_000.0,
                5_600_000.0, 4_800_000.0, 6_800_000.0, 5_200_000.0, 6_250_000.0,
            ),
            pingMs = 12,
        ),
        // Real drives first (identity), padded with sample ones so
        // row1..row4 and the "+N more" line are all there to arrange.
        disks = ((real?.disks?.takeIf { it.isNotEmpty() } ?: listOf(
            DiskState("C:", "", 512_110_190_592L, 198_000_000_000L),
            DiskState("D:", "", 1_024_220_381_184L, 640_000_000_000L),
        )) + listOf(
            DiskState("Sample E:", "", 512_110_190_592L, 300_000_000_000L),
            DiskState("Sample F:", "", 256_055_095_296L, 90_000_000_000L),
            DiskState("Sample G:", "", 1_024_220_381_184L, 500_000_000_000L),
            DiskState("Sample H:", "", 512_110_190_592L, 120_000_000_000L),
        )).take(5),
        processes = processes,
        volume = VolumeState(
            available = true,
            level = 65,
            muted = false,
            deviceName = "Speakers",
        ),
        media = MediaState(
            available = true,
            title = "Sample track",
            artist = "Sample artist",
            // Paused, so the timeline stands still: static is the point.
            isPlaying = false,
            artworkId = null,
            positionMs = 72_000L,
            durationMs = 214_000L,
            canSeek = true,
        ),
        actions = (Actions.catalogue.map { it.id } + listOf(
            Actions.MEDIA_PREVIOUS,
            Actions.MEDIA_PLAY_PAUSE,
            Actions.MEDIA_NEXT,
        )).associateWith { true },
        processRankings = ProcessRankings(
            cpu = processes,
            ram = processes.sortedByDescending { it.memoryBytes },
            gpu = processes.sortedByDescending { it.gpuPercent ?: 0.0 },
        ),
        mediaSessions = MediaSessionsState(
            mode = MediaSelectionMode.AUTO,
            selectedId = "editor-sample-media",
            sessions = listOf(
                MediaSessionState(
                    "editor-sample-media", "Music", "Sample track", "Sample artist", false,
                ),
                MediaSessionState(
                    "editor-sample-video", "Video", "Sample video", null, false,
                ),
            ),
        ),
        gpu = GpuState(
            available = true,
            adapterName = "Sample GPU",
            utilizationPercent = 57.0,
            history = listOf(
                24.0, 36.0, 30.0, 50.0, 68.0, 56.0, 74.0, 62.0, 48.0, 57.0,
            ),
            engineName = "3D",
            dedicatedUsedBytes = 4_600_000_000L,
            dedicatedTotalBytes = 8_589_934_592L,
            sharedUsedBytes = null,
            sharedTotalBytes = null,
            temperatureCelsius = 62.0,
        ),
        appAudio = AppAudioState(
            available = true,
            deviceName = "Speakers",
            // Six, so a mixer showing its four app sliders a page
            // (or five on a wider tile) still has its paging strip
            // to arrange; a tile wide enough for all six honestly
            // has no strip, as the live panel would not either.
            sessions = listOf(
                AppAudioSession("editor-sample-1", "Music", 80, false, true),
                AppAudioSession("editor-sample-2", "Browser", 55, false, true),
                AppAudioSession("editor-sample-3", "Game", 70, false, false),
                AppAudioSession("editor-sample-4", "Chat", 40, false, false),
                AppAudioSession("editor-sample-5", "Editor", 65, false, false),
                AppAudioSession("editor-sample-6", "Video", 50, false, true),
            ),
        ),
        cpuTemperatureCelsius = 58.0,
        // Clearly a sample, like the GPU's: never a guess at the
        // hardware in the user's PC.
        cpuName = "Sample CPU",
        // Six, so a brightness mixer has a full page and its paging
        // strip to arrange, and the single tile's selector lists
        // real choices; a tile wide enough for all six honestly has
        // no strip, as the live panel would not either.
        displays = listOf(
            DisplayState("0".repeat(31) + "1", "Sample display", 70, true, "internal"),
            DisplayState("0".repeat(31) + "2", "Sample monitor", 55, true, "external"),
            DisplayState("0".repeat(31) + "6", "Sample screen", 80, true, "external"),
            DisplayState("0".repeat(31) + "7", "Sample panel", 45, true, "external"),
            DisplayState("0".repeat(31) + "8", "Sample TV", 65, true, "external"),
            DisplayState("0".repeat(31) + "9", "Sample projector", 50, true, "external"),
        ),
        // Identity carries over, like the PC name: a saved legacy
        // taskbar tile names the real pinned apps.
        taskbarApps = real?.taskbarApps,
        // Representative, like every sample value here: toggles on
        // and off with their details, actions plain, and Network
        // honestly unavailable — every element still there to arrange.
        windowsControls = listOf(
            WindowsControlState("location", true, true),
            WindowsControlState("night-light", true, false),
            WindowsControlState("all-settings", true, null),
            WindowsControlState("network", false, null, "No Wi-Fi"),
            WindowsControlState("connect", true, null),
            WindowsControlState("project", true, null),
            WindowsControlState("vpn", true, false, "Sample VPN"),
            WindowsControlState("focus-assist", true, true, "Priority only"),
            WindowsControlState("screen-snip", true, null),
        ),
        windowsControlsCurrent = true,
        audioDevices = AudioDevicesState(
            outputs = listOf(
                AudioDeviceState("0".repeat(31) + "3", "Speakers", true),
                AudioDeviceState("0".repeat(31) + "4", "Headphones", false),
            ),
            inputs = listOf(
                AudioDeviceState("0".repeat(31) + "5", "Microphone", true),
            ),
        ),
    )
}

/**
 * The sample with one named drive guaranteed, for a drive stat tile
 * whose drive the sample (or a PC that is away) does not carry: its
 * value and bar must still be there to arrange. Editor-only, like
 * everything here.
 */
fun editorSampleWithDrive(state: DeckState, drive: String?): DeckState =
    if (drive.isNullOrBlank() || state.disks.any { it.name == drive }) {
        state
    } else {
        state.copy(
            disks = state.disks +
                DiskState(drive, "", 512_110_190_592L, 198_000_000_000L),
        )
    }
