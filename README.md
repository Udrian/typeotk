# typeotk

## Loading graphics content

Textures and fonts can be loaded synchronously from the game update thread.
OpenGL resource operations run on the game-frame thread before the load returns.
Texture creation and font size changes and cleanup follow the same rule.

Synchronous graphics operations are not supported from draw workers, because
the game-frame thread waits for them. Calls from other threads run inline and
require the appropriate OpenGL context to be current.