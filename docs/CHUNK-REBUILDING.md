# Chunk rebuild behavior in MazClient 26.2

MazClient's FPS Booster selects Minecraft's `PrioritizeChunkUpdates.NONE` mode while enabled. This is the threaded chunk-section rebuild strategy: chunk sections are compiled on worker threads instead of forcing nearby rebuilds to block the render thread.

The setting is captured before the booster changes it and restored when the booster is disabled. Render distance and simulation distance are never readjusted or capped by the booster.

This affects client-side chunk-section compilation/render updates. It does not change server chunk transmission, server view distance, world generation, or network latency. If chunks arrive late from a multiplayer server, this client setting cannot make the server send them faster.

The threaded mode is also Minecraft's normal default. It mainly helps when a player's existing Chunk Builder setting was set to one of the blocking modes; it is not a guaranteed FPS increase on systems already using threaded updates.
