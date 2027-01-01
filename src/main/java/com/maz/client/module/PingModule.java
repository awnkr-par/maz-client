package com.maz.client.module;

/** Displays the latest latency value reported by Minecraft's server player list. */
public class PingModule extends Module {
    private int latestRawPing = -1;
    private String displayText = "Ping: -- ms";

    public PingModule() {
        super("Ping", ModuleCategory.HUD);
    }

    public void sample(int rawPing) {
        if (rawPing < 0 || rawPing > 60_000 || rawPing == latestRawPing) return;
        latestRawPing = rawPing;
        displayText = "Ping: " + latestRawPing + " ms";
    }

    public String getDisplayText() {
        return displayText;
    }

    @Override
    protected void onDisable() {
        latestRawPing = -1;
        displayText = "Ping: -- ms";
    }
}
