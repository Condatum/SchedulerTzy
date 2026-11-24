let apiLoadPromise = null;
let player = null;
let isPlayerReady = false;
let activeDotNetRef = null;
let initGeneration = 0;
let pendingBroadcast = null;
let desiredMuted = true;
let desiredVolume = 80;
let fullscreenBound = false;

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
                script.remove();
                apiLoadPromise = null;
                reject(new Error('Failed to load YouTube IFrame API script.'));
            },
            { once: true }
        );
    });

    return apiLoadPromise;
}

function clampVolume(volume) {
    return Math.max(0, Math.min(100, Math.round(Number(volume) || 0)));
}

function ensureFullscreenSync() {
    if (fullscreenBound || typeof document === 'undefined') {
        return;
    }

    fullscreenBound = true;
    document.addEventListener('fullscreenchange', () => {
        activeDotNetRef
            ?.invokeMethodAsync('OnFullscreenChanged', Boolean(document.fullscreenElement))
            .catch(() => {});
    });
}

/**
 * Initializes (or replaces) the singleton YouTube broadcast player inside containerId.
 */
export async function initPlayer(containerId, dotNetRef, videoId, startSeconds = 0, startMuted = true, initialVolume = 80) {
    const generation = ++initGeneration;
    destroyCurrentPlayer();
    ensureFullscreenSync();

    desiredMuted = Boolean(startMuted);
    desiredVolume = clampVolume(initialVolume);
    pendingBroadcast = null;
    activeDotNetRef = dotNetRef;

    await ensureYouTubeApi();

    if (generation !== initGeneration) {
        return;
    }

    const container = document.getElementById(containerId);
    if (!container) {
        return;
    }

    const clampedStart = Math.max(0, Math.floor(Number(startSeconds) || 0));
    isPlayerReady = false;

    player = new window.YT.Player(containerId, {
        width: '100%',
        height: '100%',
        videoId,
        playerVars: {
            autoplay: 1,
            mute: (pendingBroadcast?.isMuted ?? desiredMuted) ? 1 : 0,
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
                if (typeof event.target.setVolume === 'function') {
                    event.target.setVolume(desiredVolume);
                }

                if (pendingBroadcast) {
                    const queued = pendingBroadcast;
                    pendingBroadcast = null;
                    desiredMuted = Boolean(queued.isMuted);
                    applyMuteState(event.target, desiredMuted);
                    event.target.loadVideoById({
                        videoId: queued.videoId,
                        startSeconds: queued.startSeconds,
                    });
                    if (typeof event.target.playVideo === 'function') {
                        event.target.playVideo();
                    }
                    return;
                }

                applyMuteState(event.target, desiredMuted);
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
    const clampedStart = Math.max(0, Math.floor(Number(startSeconds) || 0));
    desiredMuted = Boolean(isMuted);

    if (!player || !isPlayerReady || typeof player.loadVideoById !== 'function') {
        pendingBroadcast = {
            videoId,
            startSeconds: clampedStart,
            isMuted: desiredMuted,
        };
        return;
    }

    pendingBroadcast = null;
    applyMuteState(player, desiredMuted);
    if (typeof player.setVolume === 'function') {
        player.setVolume(desiredVolume);
    }
    player.loadVideoById({
        videoId,
        startSeconds: clampedStart,
    });
    if (typeof player.playVideo === 'function') {
        player.playVideo();
    }
}

/**
 * Corrects playback drift and prevents live-TV channels from remaining paused or blocked unmuted.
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
    } else if (state === -1 || state === 5) {
        // Browser policy blocked unmuted autoplay: fall back to muted playback so the broadcast airs cleanly.
        if (!desiredMuted) {
            desiredMuted = true;
            applyMuteState(player, true);
            activeDotNetRef?.invokeMethodAsync('OnAutoplayMutedFallback').catch(() => {});
        }
        if (typeof player.seekTo === 'function') {
            player.seekTo(targetSeconds, true);
        }
        if (typeof player.playVideo === 'function') {
            player.playVideo();
        }
    }
}

/**
 * Sets mute state on the active player.
 */
export async function setMuted(muted) {
    desiredMuted = Boolean(muted);
    if (!player || !isPlayerReady) {
        return;
    }
    applyMuteState(player, desiredMuted);
    if (!desiredMuted && typeof player.setVolume === 'function') {
        player.setVolume(desiredVolume);
    }
}

/**
 * Sets playback volume (0-100) on the active player.
 */
export async function setVolume(volume) {
    desiredVolume = clampVolume(volume);
    if (!player || !isPlayerReady || typeof player.setVolume !== 'function') {
        return;
    }
    player.setVolume(desiredVolume);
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
    pendingBroadcast = null;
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
