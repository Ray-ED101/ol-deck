package com.rayed.deck

import com.rayed.deck.util.formatProcessCpu
import com.rayed.deck.util.friendlyProcessName
import org.junit.Assert.assertEquals
import org.junit.Test

class ProcessDisplayTests {

    @Test
    fun `one decimal under ten percent`() {
        assertEquals("0.0%", formatProcessCpu(0.0))
        assertEquals("0.0%", formatProcessCpu(0.04))
        assertEquals("0.4%", formatProcessCpu(0.4))
        assertEquals("0.4%", formatProcessCpu(0.44))
        assertEquals("3.5%", formatProcessCpu(3.45))
        assertEquals("9.9%", formatProcessCpu(9.94))
    }

    @Test
    fun `whole numbers at and above ten percent`() {
        // Decided on the rounded value: 9.96 rounds to 10, so it reads
        // "10%" and never the one-decimal "10.0%".
        assertEquals("10%", formatProcessCpu(9.96))
        assertEquals("10%", formatProcessCpu(10.0))
        assertEquals("10%", formatProcessCpu(10.4))
        assertEquals("11%", formatProcessCpu(10.5))
        assertEquals("42%", formatProcessCpu(42.2))
        assertEquals("100%", formatProcessCpu(99.6))
    }

    @Test
    fun `out of range process cpu clamps`() {
        assertEquals("0.0%", formatProcessCpu(-5.0))
        assertEquals("100%", formatProcessCpu(140.0))
        assertEquals("0.0%", formatProcessCpu(Double.NaN))
        assertEquals("0.0%", formatProcessCpu(Double.POSITIVE_INFINITY))
    }

    @Test
    fun `known processes read as the app people know`() {
        assertEquals("Chrome", friendlyProcessName("chrome"))
        assertEquals("Brave", friendlyProcessName("brave"))
        assertEquals("WhatsApp", friendlyProcessName("WhatsApp.Root"))
        assertEquals("Explorer", friendlyProcessName("explorer"))
        assertEquals("VS Code", friendlyProcessName("Code"))
        assertEquals("Edge", friendlyProcessName("msedge"))
        assertEquals("Firefox", friendlyProcessName("firefox"))
        assertEquals("Discord", friendlyProcessName("Discord"))
        assertEquals("Spotify", friendlyProcessName("Spotify"))
        assertEquals("Task Manager", friendlyProcessName("Taskmgr"))
        assertEquals("Terminal", friendlyProcessName("WindowsTerminal"))
        assertEquals("Visual Studio", friendlyProcessName("devenv"))
        assertEquals("Premiere Pro", friendlyProcessName("Adobe Premiere Pro"))
        assertEquals("Settings", friendlyProcessName("SystemSettings"))
        assertEquals("PowerShell", friendlyProcessName("powershell"))
    }

    @Test
    fun `exe and case do not matter for a known process`() {
        assertEquals("Chrome", friendlyProcessName("chrome.exe"))
        assertEquals("VS Code", friendlyProcessName("CODE.EXE"))
        assertEquals("WhatsApp", friendlyProcessName(" WhatsApp.Root.exe "))
    }

    @Test
    fun `unknown processes keep their own name`() {
        // Only a trailing .exe comes off; case, dots, hyphens and inner
        // spacing stay exactly as reported, so nothing is mangled.
        assertEquals("MyCustomApp", friendlyProcessName("MyCustomApp.exe"))
        assertEquals("some-tool", friendlyProcessName("some-tool"))
        assertEquals("Foo.Bar", friendlyProcessName("Foo.Bar"))
        assertEquals("csrss", friendlyProcessName("csrss"))
        assertEquals("My App 2", friendlyProcessName("My App 2"))
        assertEquals("exe", friendlyProcessName("exe"))
        assertEquals("", friendlyProcessName(""))
    }
}
