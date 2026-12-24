// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

(() => {
    'use strict';

    const endpoint = new URL(document.currentScript.dataset.updates);
    if (location.origin !== endpoint.origin || typeof window.fetch !== 'function') return;

    let after = 0;
    let timer = null;
    let controller = null;
    let inFlight = false;
    let pageActive = true;

    function schedule(delay) {
        if (!pageActive || document.hidden || inFlight || timer !== null) return;
        timer = window.setTimeout(poll, delay);
    }

    function stop() {
        if (timer !== null) {
            window.clearTimeout(timer);
            timer = null;
        }
        if (controller !== null) controller.abort();
    }

    async function poll() {
        timer = null;
        if (!pageActive || document.hidden || inFlight) return;

        inFlight = true;
        let delay = 350;
        let timeout = null;
        try {
            const options = { method: 'GET', cache: 'no-store', credentials: 'omit', redirect: 'error' };
            if (typeof window.AbortController === 'function') {
                controller = new window.AbortController();
                options.signal = controller.signal;
                timeout = window.setTimeout(() => controller.abort(), 5000);
            }

            const response = await window.fetch(endpoint.href + '?after=' + after, options);
            if (response.status === 204) return;
            if (!response.ok) {
                delay = 1000;
                return;
            }

            const frame = await response.json();
            if (!pageActive || document.hidden) return;
            if (!Number.isSafeInteger(frame.revision) || frame.revision <= after) {
                delay = 1000;
                return;
            }

            if (typeof frame.dark === 'boolean') {
                window.furinaMarkdown.theme(frame.dark ? 'dark' : 'light');
            }
            if (typeof frame.update === 'string') {
                window.furinaMarkdown.receive(frame.update, true, true);
            }
            if (frame.bottom === true) window.furinaMarkdown.bottom();

            after = frame.revision;
            delay = 0;
        } catch {
            delay = 1000;
        } finally {
            if (timeout !== null) window.clearTimeout(timeout);
            controller = null;
            inFlight = false;
            schedule(delay);
        }
    }

    document.addEventListener('visibilitychange', () => {
        if (document.hidden) stop();
        else schedule(0);
    });
    window.addEventListener('pagehide', () => {
        pageActive = false;
        stop();
    });
    window.addEventListener('pageshow', () => {
        pageActive = true;
        schedule(0);
    });
    schedule(0);
})();
