let apiLoadPromise = null;
let player = null;
let isPlayerReady = false;
let activeDotNetRef = null;
let initGeneration = 0;

/**
 * Loads the YouTube IFrame Player API script once and resolves with window.YT.
 */
export async function ensureYouTubeApi() {
    if (window.YT?.Player) {
        return window.YT;
    }

    if (apiLoadPromise) {
        return apiLoadPromise;
    }

    apiLoadPromise = new Promise((resolve, reject) => {
        const previousReady = window.onYouTubeIframeAPIReady;
        window.onYouTubeIframeAPIReady = () => {
            if (typeof previousReady === 'function') {
                try {
                    previousReady();
                } catch {
                    // Ignore unrelated third-party ready handler failures.
                }
            }
            resolve(window.YT);
        };

        if (window.YT?.Player) {
            resolve(window.YT);
            return;
        }

        const apiUrl = 'https://www.youtube.com/iframe_api';
        let script = document.querySelector(`script[src="${apiUrl}"]`);

        if (!script) {
            script = document.createElement('script');
            script.src = apiUrl;
            script.async = true;
            script.referrerPolicy = 'strict-origin-when-cross-origin';
            (document.head ?? document.body ?? document.documentElement).appendChild(script);
        }

        script.addEventListener(
            'error',
            () => {
                apiLoadPromise = null;
                reject(new Error('Failed to load YouTube IFrame API script.'));
            },
            { once: true }
        );
    });

    return apiLoadPromise;
}

/**
 * Initializes (or replaces) the singleton YouTube broadcast player inside containerId.
 */
export async function initPlayer(containerId, dotNetRef, videoId, startSeconds = 0, startMuted = true) {
    const generation = ++initGeneration;
    destroyCurrentPlayer();

    await ensureYouTubeApi();

    if (generation !== initGeneration) {
        return;
    }

    const container = document.getElementById(containerId);
    if (!container) {
        return;
    }

    const clampedStart = Math.max(0, Math.floor(Number(startSeconds) || 0));
    const muted = Boolean(startMuted);
    activeDotNetRef = dotNetRef;
    isPlayerReady = false;

    player = new window.YT.Player(containerId, {
        width: '100%',
        height: '100%',
        videoId,
        playerVars: {
            autoplay: 1,
            mute: muted ? 1 : 0,
            controls: 0,
            disablekb: 1,
            rel: 0,
            modestbranding: 1,
            iv_load_policy: 3,
            playsinline: 1,
            start: clampedStart,
        },
        events: {
            onReady: (event) => {
                if (generation !== initGeneration) {
                    return;
                }
                isPlayerReady = true;
                applyMuteState(event.target, muted);
                if (clampedStart > 0 && typeof event.target.seekTo === 'function') {
                    event.target.seekTo(clampedStart, true);
                }
                if (typeof event.target.playVideo === 'function') {
                    event.target.playVideo();
                }
            },
            onStateChange: (event) => {
                if (generation !== initGeneration || !activeDotNetRef) {
                    return;
                }
                if (event.data === window.YT?.PlayerState?.ENDED) {
                    activeDotNetRef.invokeMethodAsync('OnPlayerEnded').catch(() => {});
                }
            },
            onError: (event) => {
                if (generation !== initGeneration || !activeDotNetRef) {
                    return;
                }
                activeDotNetRef.invokeMethodAsync('OnPlayerError', event.data).catch(() => {});
            },
        },
    });
}

/**
 * Switches the active player to another scheduled program at the requested offset.
 */
export async function loadBroadcast(videoId, startSeconds = 0, isMuted = true) {
    if (!player || !isPlayerReady || typeof player.loadVideoById !== 'function') {
        return;
    }

    const clampedStart = Math.max(0, Math.floor(Number(startSeconds) || 0));
    applyMuteState(player, Boolean(isMuted));
    player.loadVideoById({
        videoId,
        startSeconds: clampedStart,
    });
    if (typeof player.playVideo === 'function') {
        player.playVideo();
    }
}

/**
 * Corrects playback drift and prevents live-TV channels from remaining paused.
 */
export async function syncDrift(expectedSeconds) {
    if (!player || !isPlayerReady || typeof player.getPlayerState !== 'function') {
        return;
    }

    const targetSeconds = Math.max(0, Number(expectedSeconds) || 0);
    const state = player.getPlayerState();

    if (state === 1) {
        const currentTime = typeof player.getCurrentTime === 'function' ? player.getCurrentTime() : targetSeconds;
        if (Math.abs(currentTime - targetSeconds) > 4.5) {
            player.seekTo(targetSeconds, true);
        }
    } else if (state === 2) {
        player.seekTo(targetSeconds, true);
        if (typeof player.playVideo === 'function') {
            player.playVideo();
        }
    }
}

/**
 * Sets mute state on the active player.
 */
export async function setMuted(muted) {
    if (!player || !isPlayerReady) {
        return;
    }
    applyMuteState(player, Boolean(muted));
}

/**
 * Sets playback volume (0-100) on the active player.
 */
export async function setVolume(volume) {
    if (!player || !isPlayerReady || typeof player.setVolume !== 'function') {
        return;
    }
    const clamped = Math.max(0, Math.min(100, Math.round(Number(volume) || 0)));
    player.setVolume(clamped);
}

/**
 * Toggles fullscreen mode on the TV viewport wrapper element.
 */
export async function toggleFullscreen(wrapperElement) {
    try {
        if (document.fullscreenElement) {
            await document.exitFullscreen();
            return false;
        }

        const target = wrapperElement ?? document.documentElement;
        if (target && typeof target.requestFullscreen === 'function') {
            await target.requestFullscreen();
            return true;
        }
    } catch {
        // Ignore fullscreen rejection when disallowed by browser policy.
    }

    return Boolean(document.fullscreenElement);
}

/**
 * Destroys the active YouTube player and detaches the Blazor callback reference.
 */
export async function disposePlayer() {
    initGeneration++;
    destroyCurrentPlayer();
}

/**
 * Opens a native <dialog> modally and attaches a drag-safe light-dismiss fallback when closedBy is unsupported.
 */
export async function openModalDialog(dialogEl) {
    if (!dialogEl) {
        return;
    }

    if (
        !('closedBy' in HTMLDialogElement.prototype)
        && dialogEl.getAttribute('closedby') === 'any'
        && !dialogEl.dataset.fallbackWired
    ) {
        dialogEl.dataset.fallbackWired = 'true';

        // Check coordinates rather than event.target because the <dialog> element itself is the
        // target for its own padding/border as well as the backdrop.
        const isOutsideDialog = (event) => {
            const rect = dialogEl.getBoundingClientRect();
            return (
                event.clientX < rect.left
                || event.clientX > rect.right
                || event.clientY < rect.top
                || event.clientY > rect.bottom
            );
        };

        let pressedOutside = false;
        dialogEl.addEventListener('pointerdown', (event) => {
            pressedOutside = isOutsideDialog(event);
        });
        dialogEl.addEventListener('pointerup', (event) => {
            // Require both press and release outside so text-selection drags ending on the backdrop do not dismiss.
            const shouldClose = pressedOutside && isOutsideDialog(event);
            pressedOutside = false;
            if (shouldClose && dialogEl.open) {
                dialogEl.close();
            }
        });
        dialogEl.addEventListener('pointercancel', () => {
            pressedOutside = false;
        });
    }

    if (!dialogEl.open) {
        dialogEl.showModal();
    }
}

/**
 * Closes an open native <dialog>.
 */
export async function closeModalDialog(dialogEl) {
    if (dialogEl?.open) {
        dialogEl.close();
    }
}

function applyMuteState(target, muted) {
    if (!target) {
        return;
    }

    if (muted) {
        if (typeof target.mute === 'function') {
            target.mute();
        }
    } else if (typeof target.unMute === 'function') {
        target.unMute();
    }
}

function destroyCurrentPlayer() {
    isPlayerReady = false;
    activeDotNetRef = null;
    if (player) {
        try {
            if (typeof player.destroy === 'function') {
                player.destroy();
            }
        } catch {
            // Ignore teardown errors when Blazor removes the host element before disposal.
        }
        player = null;
    }
}
