'use strict';

(() => {
    const steps = [
        ['rule-library', 'right', 'Start in the rule library',
            'Select a rule to see what it checks, or choose + to create a rule you can reuse across workflows.'],
        ['workflow-library', 'right', 'Choose a workflow',
            'Open Purchase Approval to try the demo, or choose + to build your own workflow.'],
        ['canvas-actions', 'bottom', 'Build on the canvas',
            'Drag a rule from the library onto the canvas to attach it. Drag a card to either side of another card to reorder it. You can also use Add rule.'],
        ['inspector-heading', 'left', 'Edit a rule',
            'Select a card and use Properties to edit its conditions and outcome. Choose Save rule to update the reusable rule.'],
        ['test-heading', 'top', 'Run a sample',
            'Enter sample input or load a saved test case. Choose Run test to see matching rules highlighted on the canvas.'],
        ['workflow-actions', 'bottom', 'Validate and save',
            'Choose Validate to check the workflow, then Save workflow to keep its rules and their order.']
    ];

    const get = id => document.getElementById(id);
    const panel = get('workspace-tour');
    const help = get('workspace-help');
    const next = get('tour-next');
    const seenKey = 'rulesengine-studio-tour-v1';
    let index = 0;
    let anchor;
    let pendingPosition;

    function seen() {
        try {
            return localStorage.getItem(seenKey) === 'seen';
        } catch {
            return false;
        }
    }

    function close() {
        try {
            localStorage.setItem(seenKey, 'seen');
        } catch {
            // The help button remains available when browser storage is disabled.
        }
        anchor?.classList.remove('tour-target');
        anchor = null;
        panel.hidden = true;
        help.focus({ preventScroll: true });
    }

    function showStep() {
        anchor?.classList.remove('tour-target');
        const [id, , title, description] = steps[index];
        if (id === 'canvas-actions') get('canvas-tab').click();
        if (id === 'test-heading' && get('test-body').hidden) get('toggle-test').click();
        anchor = get(id);
        anchor.classList.add('tour-target');
        get('tour-step').textContent = 'Step ' + (index + 1) + ' of ' + steps.length;
        get('tour-title').textContent = title;
        get('tour-description').textContent = description;
        get('tour-back').hidden = index === 0;
        next.textContent = index === steps.length - 1 ? 'Done' : 'OK';
        const rect = anchor.getBoundingClientRect();
        if (rect.top < 10 || rect.bottom > window.innerHeight - 10)
            anchor.scrollIntoView({ block: 'center', inline: 'nearest' });
        position();
    }

    function start() {
        index = 0;
        panel.hidden = false;
        showStep();
        panel.focus({ preventScroll: true });
    }

    function position() {
        if (!anchor) return;
        const rect = anchor.getBoundingClientRect();
        const gap = 13;
        const edge = 10;
        const { offsetWidth: width, offsetHeight: height } = panel;
        const screenWidth = document.documentElement.clientWidth;
        const screenHeight = window.innerHeight;
        const centerX = rect.left + rect.width / 2;
        const centerY = rect.top + rect.height / 2;
        const spaces = { left: rect.left, right: screenWidth - rect.right,
            top: rect.top, bottom: screenHeight - rect.bottom };
        const preferred = steps[index][1];
        const order = [preferred, ...['right', 'left', 'bottom', 'top'].filter(item => item !== preferred)];
        const room = side => spaces[side] - gap - edge - (side === 'left' || side === 'right' ? width : height);
        const side = order.find(item => room(item) >= 0) ?? order.reduce((best, item) => room(item) > room(best) ? item : best);
        const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
        const x = clamp(side === 'left' ? rect.left - gap - width : side === 'right' ? rect.right + gap :
            centerX - width / 2, edge, screenWidth - width - edge);
        const y = clamp(side === 'top' ? rect.top - gap - height : side === 'bottom' ? rect.bottom + gap :
            centerY - height / 2, edge, screenHeight - height - edge);
        panel.style.left = x + 'px';
        panel.style.top = y + 'px';
        panel.style.setProperty('--arrow-x', clamp(centerX - x, 16, width - 16) + 'px');
        panel.style.setProperty('--arrow-y', clamp(centerY - y, 16, height - 16) + 'px');
        panel.dataset.side = rect.bottom < 0 || rect.top > screenHeight ? 'none' : side;
    }

    function schedulePosition() {
        if (!anchor || pendingPosition) return;
        pendingPosition = requestAnimationFrame(() => {
            pendingPosition = null;
            position();
        });
    }

    help.addEventListener('click', start);
    get('tour-close').addEventListener('click', close);
    get('tour-back').addEventListener('click', () => {
        index--;
        showStep();
        if (index === 0) next.focus({ preventScroll: true });
    });
    next.addEventListener('click', () => {
        if (index === steps.length - 1) close();
        else {
            index++;
            showStep();
        }
    });
    document.addEventListener('keydown', event => {
        if (!panel.hidden && event.key === 'Escape' && !document.querySelector('dialog[open]')) {
            event.preventDefault();
            close();
        }
    });
    document.addEventListener('studio-ready', () => {
        if (panel.hidden && !seen()) start();
    }, { once: true });
    window.addEventListener('resize', schedulePosition);
    window.addEventListener('scroll', schedulePosition, true);
    document.addEventListener('studio-layout', schedulePosition);
})();
