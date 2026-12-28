'use strict';

(() => {
    const byId = id => document.getElementById(id);
    const workspace = document.querySelector('.workspace');
    const testPanel = document.querySelector('.test-panel');

    function resizer({ handle, panel, container, property, horizontal, bounds }) {
        const storageKey = 'rulesengine-studio:' + property;
        const size = () => Math.round(horizontal ? panel.getBoundingClientRect().width : panel.getBoundingClientRect().height);
        const coordinate = event => horizontal ? event.clientX : event.clientY;
        const direction = horizontal ? 1 : -1;
        let preference;
        let drag;

        try {
            const stored = Number(localStorage.getItem(storageKey));
            if (stored > 0 && Number.isFinite(stored)) preference = stored;
        } catch {
            // Resizing still works when browser storage is disabled.
        }

        function clamp(value) {
            const [min, max] = bounds();
            return Math.round(Math.max(min, Math.min(max, value)));
        }

        function updateAria() {
            const [min, max] = bounds();
            const value = clamp(size());
            handle.setAttribute('aria-valuemin', String(min));
            handle.setAttribute('aria-valuemax', String(max));
            handle.setAttribute('aria-valuenow', String(value));
            handle.setAttribute('aria-valuetext', value + ' pixels');
        }

        function apply() {
            if (preference === undefined) container.style.removeProperty(property);
            else container.style.setProperty(property, clamp(preference) + 'px');
            updateAria();
            document.dispatchEvent(new Event('studio-layout'));
        }

        function save() {
            try {
                if (preference === undefined) localStorage.removeItem(storageKey);
                else localStorage.setItem(storageKey, String(preference));
            } catch {
                // Keep the current size in memory.
            }
        }

        handle.addEventListener('pointerdown', event => {
            if (!event.isPrimary || event.button !== 0) return;
            event.preventDefault();
            handle.focus({ preventScroll: true });
            handle.setPointerCapture(event.pointerId);
            drag = { id: event.pointerId, start: coordinate(event), size: size() };
            handle.classList.add('resizing');
            document.body.classList.add('layout-resizing');
        });
        handle.addEventListener('pointermove', event => {
            if (drag?.id !== event.pointerId) return;
            preference = clamp(drag.size + direction * (coordinate(event) - drag.start));
            apply();
        });
        handle.addEventListener('lostpointercapture', () => {
            drag = null;
            handle.classList.remove('resizing');
            document.body.classList.remove('layout-resizing');
            save();
        });
        handle.addEventListener('keydown', event => {
            const [min, max] = bounds();
            const increase = horizontal ? 'ArrowRight' : 'ArrowUp';
            const decrease = horizontal ? 'ArrowLeft' : 'ArrowDown';
            const step = event.shiftKey ? 48 : 16;
            if (event.key === increase) preference = clamp(size() + step);
            else if (event.key === decrease) preference = clamp(size() - step);
            else if (event.key === 'Home') preference = min;
            else if (event.key === 'End') preference = max;
            else return;
            event.preventDefault();
            apply();
            save();
        });
        handle.addEventListener('dblclick', () => {
            preference = undefined;
            apply();
            save();
        });
        window.addEventListener('resize', apply);
        document.addEventListener('studio-test-panel-toggle', apply);
        new ResizeObserver(updateAria).observe(panel);
        apply();
    }

    resizer({
        handle: byId('library-resizer'), panel: byId('library-panel'), container: workspace,
        property: '--library-width', horizontal: true,
        bounds: () => {
            const width = workspace.clientWidth;
            return [144, Math.max(144, Math.min(480, Math.floor(width * 0.43)))];
        }
    });

    resizer({
        handle: byId('test-resizer'), panel: byId('test-body'), container: testPanel,
        property: '--test-height', horizontal: false,
        bounds: () => {
            const min = parseInt(getComputedStyle(testPanel).getPropertyValue('--test-min-height'), 10);
            if (window.innerWidth < 1000) return [min, Math.max(min, Math.floor(window.innerHeight * 0.8))];

            const stage = document.querySelector('.stage');
            const canvasMinimum = parseInt(getComputedStyle(stage).minHeight, 10);
            const panelChrome = byId('test-heading').offsetHeight + byId('test-resizer').offsetHeight + 15;
            const available = workspace.getBoundingClientRect().bottom - stage.getBoundingClientRect().top;
            return [min, Math.max(min, Math.floor(available - canvasMinimum - panelChrome))];
        }
    });
})();
