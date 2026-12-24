// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

(() => {
    'use strict';

    const content = document.getElementById('document');
    let chunks = [];

    function enhance(scope) {
        const sections = scope.matches('.markdown[id]') ? [scope] : scope.querySelectorAll('.markdown[id]');
        for (const section of sections) {
            for (const reference of section.querySelectorAll('[id]')) {
                reference.id = section.id + '-' + reference.id;
            }
            for (const link of section.querySelectorAll('a[href^="#"]')) {
                const href = link.getAttribute('href');
                link.setAttribute('href', '#' + section.id + '-' + href.slice(1));
            }
        }

        for (const table of scope.querySelectorAll('table')) {
            const wrapper = document.createElement('div');
            wrapper.className = 'table-scroll';
            wrapper.tabIndex = 0;
            table.replaceWith(wrapper);
            wrapper.append(table);
        }

        if (!window.katex) return;

        for (const formula of scope.querySelectorAll('[data-math]')) {
            const source = formula.textContent.trim();
            if (source.length === 0 || source.length > 8192) continue;

            try {
                window.katex.render(source, formula, {
                    displayMode: formula.dataset.math === 'display',
                    output: 'htmlAndMathml',
                    throwOnError: true,
                    trust: false,
                    maxExpand: 1000,
                    maxSize: 20
                });
            } catch {
                formula.textContent = source;
                formula.classList.add('math-fallback');
            }
        }
    }

    function bottom() {
        window.scrollTo(0, document.scrollingElement.scrollHeight);
    }

    function apply(update) {
        const scroll = document.scrollingElement;
        const previousHeight = scroll.scrollHeight;
        const previousTop = scroll.scrollTop;
        const following = previousHeight - scroll.clientHeight - previousTop < 80;

        if (update.content !== null) {
            content.innerHTML = update.content;
            enhance(content);
        }
        for (const patch of update.patches) {
            const target = document.getElementById(patch.id);
            if (target && content.contains(target)) {
                target.innerHTML = patch.html;
                enhance(target);
            }
        }

        if (update.resetScroll || (following && !update.prepend)) {
            bottom();
        } else if (update.prepend) {
            scroll.scrollTop = previousTop + scroll.scrollHeight - previousHeight;
        } else if (update.content !== null) {
            scroll.scrollTop = previousTop;
        }
    }

    function receive(chunk, first, last) {
        if (first) chunks = [];
        chunks.push(chunk);
        if (!last) return;

        const payload = chunks.join('');
        chunks = [];
        apply(JSON.parse(payload));
    }

    content.addEventListener('click', event => {
        const link = event.target.closest('a[href^="#"]');
        if (!link) return;
        event.preventDefault();
        const target = document.getElementById(link.getAttribute('href').slice(1));
        if (target) target.scrollIntoView({ block: 'nearest' });
    });

    window.furinaMarkdown = Object.freeze({
        receive,
        bottom,
        theme: theme => { document.documentElement.style.colorScheme = theme; }
    });
})();
