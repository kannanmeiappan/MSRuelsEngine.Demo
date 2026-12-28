'use strict';

const $ = id => document.getElementById(id);
const operators = { eq: '＝', ne: '≠', lt: '<', lte: '≤', gt: '>', gte: '≥' };
const defaults = { number: 0, string: '', boolean: false };
const state = {
    rules: [], workflows: [], workflowDrafts: new Map(), ruleDrafts: new Map(),
    workflowKey: null, selected: 'workflow', pendingRule: null,
    pendingAssociation: null, results: [], ran: false, revision: 0, busy: false
};

function icon(name) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    const use = document.createElementNS(svg.namespaceURI, 'use');
    svg.setAttribute('aria-hidden', 'true');
    use.setAttribute('href', '#i-' + name);
    svg.append(use);
    return svg;
}

function element(tag, css, value) {
    const node = document.createElement(tag);
    if (css) node.className = css;
    if (value !== undefined) node.textContent = value;
    return node;
}

function button(label, css, action, symbol) {
    const node = element('button', css);
    node.type = 'button';
    if (symbol) node.append(icon(symbol));
    if (label) node.append(document.createTextNode(label));
    node.addEventListener('click', action);
    return node;
}

async function api(path, method = 'GET', data) {
    const response = await fetch('/api/' + path, {
        method, headers: data === undefined ? {} : { 'Content-Type': 'application/json' },
        body: typeof data === 'string' ? data : JSON.stringify(data)
    });
    if (response.status === 204) return null;
    const payload = await response.json();
    if (!response.ok) {
        const error = new Error(payload.detail || payload.title || 'The request could not be completed.');
        error.payload = payload;
        throw error;
    }
    return payload;
}

function workflow() {
    return state.workflowDrafts.get(state.workflowKey) ?? state.workflows.find(item => item.id === state.workflowKey);
}

function rule(id) {
    return state.ruleDrafts.get(id) ?? state.rules.find(item => item.id === id);
}

function currentRule() {
    return state.selected === 'new-rule' ? state.pendingRule : rule(state.selected);
}

function preview() {
    const definition = workflow();
    return { ...definition, ruleOverrides: definition.ruleIds.filter(id => state.ruleDrafts.has(id)).map(rule) };
}

function feedback(message, type = '', issues = []) {
    const panel = $('feedback');
    panel.hidden = !message && !issues.length;
    panel.className = 'feedback ' + type;
    panel.replaceChildren();
    if (message) panel.append(element('strong', '', message));
    if (issues.length) {
        const list = element('ul');
        for (const issue of issues) {
            const name = issue.ruleId && rule(issue.ruleId)?.name;
            const location = [name, issue.path].filter(Boolean).join(' · ');
            list.append(element('li', '', (location ? location + ' — ' : '') + issue.message));
        }
        panel.append(list);
    }
}

function failure(error) {
    feedback(error.message, 'danger', error.payload?.errors ?? []);
}

function fieldsOf(node, fields) {
    if (node?.children) node.children.forEach(child => fieldsOf(child, fields));
    else if (node?.field) fields.set(fieldReference(node), node);
}

function fieldReference(condition) {
    return condition.inputGroup ? condition.inputGroup + '.' + condition.field : condition.field;
}

function workflowFields() {
    const fields = new Map();
    workflow()?.ruleIds.forEach(id => fieldsOf(rule(id)?.condition, fields));
    return fields;
}

function fillSample() {
    const values = Object.create(null);
    const groups = new Map();
    for (const field of workflowFields().values()) {
        if (!field.inputGroup) {
            values[field.field] = defaults[field.type] ?? null;
            continue;
        }
        if (!groups.has(field.inputGroup)) groups.set(field.inputGroup, Object.create(null));
        const parts = field.field.split('.');
        let target = groups.get(field.inputGroup);
        for (const part of parts.slice(0, -1)) {
            if (!target[part] || typeof target[part] !== 'object') target[part] = Object.create(null);
            target = target[part];
        }
        target[parts.at(-1)] = defaults[field.type] ?? null;
    }
    if (groups.size && !Object.keys(values).length) {
        $('sample').value = JSON.stringify(Array.from(groups, ([InputRuleName, Parameters]) => ({ InputRuleName, Parameters })), null, 2);
    } else {
        for (const [name, parameters] of groups) values[name] = parameters;
        $('sample').value = JSON.stringify(values, null, 2);
    }
    if (!$('sample-view').hidden) showSampleJson();
}

let jsonTimer;
function changed() {
    state.revision++;
    state.results = [];
    state.ran = false;
    feedback('');
    drawHeader();
    drawLibrary();
    drawCanvas();
    drawResults();
    if (!$('json-view').hidden) {
        $('copy-json').disabled = true;
        $('engine-json').textContent = 'Generating workflow…';
        clearTimeout(jsonTimer);
        jsonTimer = setTimeout(() => showJson(false), 180);
    }
}

function redraw() {
    changed();
    drawProperties();
}

function selectWorkflow(key) {
    state.workflowKey = key;
    state.selected = workflow()?.ruleIds.find(id => rule(id)) ?? 'workflow';
    $('properties').scrollTop = 0;
    fillSample();
    redraw();
}

function selectProperties(selection, row) {
    if (selection !== state.selected) $('properties').scrollTop = 0;
    state.selected = selection;
    drawLibrary();
    drawCanvas();
    drawProperties();
    if (row) {
        const target = $('properties').querySelector('.rule-result');
        if (target) target.focus();
    }
}

function newWorkflow() {
    if (!state.workflowDrafts.has('new')) {
        state.workflowDrafts.set('new', { name: 'Untitled workflow', description: '', ruleIds: [] });
    }
    selectWorkflow('new');
    $('properties').querySelector('input')?.select();
}

function newRule(associate) {
    if (!state.pendingRule) {
        state.pendingRule = {
            name: '', description: '', successEvent: '', errorMessage: '', condition: comparison()
        };
    }
    if (associate) state.pendingAssociation = state.workflowKey;
    selectProperties('new-rule');
    $('properties').querySelector('input')?.focus();
}

function drawHeader() {
    const definition = workflow();
    $('workflow-title').textContent = definition ? definition.name || 'Untitled workflow' : 'No workflow selected';
    $('workflow-description').textContent = definition?.description || '';
    $('workflow-description').hidden = !definition?.description;
    const dirty = state.workflowDrafts.has(state.workflowKey);
    $('save-status').textContent = definition ? (dirty ? 'Unsaved changes' : 'Saved') : '';
    $('save-status').classList.toggle('dirty', dirty);
    for (const target of ['validate', 'save-workflow', 'run-test', 'json-tab', 'sample-tab', 'associate',
        'workflow-settings', 'input-node', 'generate-sample']) {
        $(target).disabled = !definition;
    }
}

function libraryItem(record, type, active, action) {
    const node = button('', 'library-item', action, type === 'workflow' ? 'flow' : 'rule');
    node.append(element('span', '', record.name || 'Untitled rule'));
    node.title = record.name || 'Untitled rule';
    node.setAttribute('aria-current', String(active));
    return node;
}

function drawLibrary() {
    const workflows = state.workflows.map(item => libraryItem(
        state.workflowDrafts.get(item.id) ?? item, 'workflow', item.id === state.workflowKey, () => selectWorkflow(item.id)));
    if (state.workflowDrafts.has('new')) {
        workflows.push(libraryItem(state.workflowDrafts.get('new'), 'workflow', state.workflowKey === 'new', () => selectWorkflow('new')));
    }
    $('workflows').replaceChildren(...(workflows.length ? workflows : [element('p', 'library-empty', 'No workflows yet')]));

    const rules = state.rules.map(item => {
        const row = libraryItem(rule(item.id), 'rule', item.id === state.selected, () => selectProperties(item.id));
        if (workflow()) row.append(ruleDragGrip(row, item.id));
        return row;
    });
    if (state.pendingRule) {
        rules.push(libraryItem(state.pendingRule, 'rule', state.selected === 'new-rule', () => selectProperties('new-rule')));
    }
    $('rules').replaceChildren(...(rules.length ? rules : [element('p', 'library-empty', 'No rules yet')]));
}

function summary(node) {
    if (node?.children) return node.children.map(child => {
        const expression = summary(child);
        return child.children ? '(' + expression + ')' : expression;
    }).join(' ' + node.logic.toUpperCase() + ' ');
    if (!node) return 'No condition';
    return [fieldReference(node) || 'Field', operators[node.operator], node.value === undefined ? '…' : JSON.stringify(node.value)].join(' ');
}

const resultFor = id => state.results.find(result => result.ruleId === id);
const resultLabel = result => result.error ? 'Error' : result.passed ? 'Matched' : 'No match';
const resultType = result => result.error ? 'error' : result.passed ? 'match' : 'miss';

function drawCanvas() {
    const definition = workflow();
    const associated = definition?.ruleIds ?? [];
    const fields = Array.from(workflowFields().keys());
    $('input-fields').textContent = fields.length ? fields.join(', ') : 'No fields';
    $('input-fields').title = fields.join(', ');
    $('input-node').hidden = !definition;
    $('input-node').classList.toggle('selected', state.selected === 'input');
    $('input-node').setAttribute('aria-pressed', String(state.selected === 'input'));
    $('rule-count').textContent = associated.length + (associated.length === 1 ? ' rule' : ' rules');
    const cards = associated.map(id => {
        const definition = rule(id);
        const result = resultFor(id);
        const card = button('', 'node', () => selectProperties(id));
        card.dataset.ruleId = id;
        card.setAttribute('aria-pressed', String(state.selected === id));
        if (result) card.classList.add(resultType(result));
        const tag = element('span', 'node-kind');
        tag.append(icon('rule'), document.createTextNode('Rule'));
        const heading = element('span', 'node-header');
        heading.append(tag);
        const indicators = element('span', 'node-indicators');
        if (result) indicators.append(element('span', 'node-status', resultLabel(result)));
        indicators.append(ruleDragGrip(card, id));
        heading.append(indicators);
        card.append(heading, element('strong', 'node-title', definition?.name || 'Missing rule'),
            element('code', 'node-condition', summary(definition?.condition)));
        if (definition?.successEvent) {
            const output = element('span', 'node-output');
            output.append(icon('arrow'), element('span', '', definition.successEvent));
            card.append(output);
        }
        return card;
    });
    $('nodes').style.setProperty('--node-count', Math.max(1, associated.length));
    $('diagram').style.setProperty('--extra-width', Math.max(0, associated.length - 3) * 214 + 'px');
    const empty = definition ? 'Drag a rule here or select Add rule.' : 'Create a workflow to get started.';
    $('nodes').replaceChildren(...(cards.length ? cards : [element('p', 'canvas-empty', empty)]));
    requestAnimationFrame(drawConnections);
}

let ruleDrag;
let dropMarker;

function startRuleDrag(source, id) {
    if (!workflow() || state.busy) return false;
    const preview = element('div', 'rule-drag-preview', rule(id)?.name || 'Rule');
    preview.setAttribute('aria-hidden', 'true');
    document.body.append(preview);
    ruleDrag = { id, source, preview, workflowKey: state.workflowKey };
    source.classList.add('rule-dragging');
    return true;
}

function clearDropMarker() {
    dropMarker?.classList.remove('drop-before', 'drop-after');
    dropMarker = null;
    $('canvas-view').classList.remove('rule-drop-active');
    $('canvas-hint').textContent = 'Rules evaluate independently';
}

function finishRuleDrag() {
    ruleDrag?.source.classList.remove('rule-dragging');
    ruleDrag?.preview.remove();
    ruleDrag = null;
    clearDropMarker();
}

function ruleDragGrip(source, id) {
    const grip = element('span', 'drag-grip');
    grip.setAttribute('aria-hidden', 'true');
    grip.title = 'Drag rule';
    grip.append(icon('grip'));
    source.classList.add('draggable-rule');
    let pointer;
    let suppressClick = false;
    source.addEventListener('pointerdown', event => {
        if (!event.isPrimary || event.button !== 0 ||
            (event.pointerType !== 'mouse' && !event.target.closest('.drag-grip'))) return;
        suppressClick = false;
        pointer = { id: event.pointerId, x: event.clientX, y: event.clientY };
        source.setPointerCapture(event.pointerId);
    });
    source.addEventListener('pointermove', event => {
        if (pointer?.id !== event.pointerId) return;
        if (!suppressClick && Math.hypot(event.clientX - pointer.x, event.clientY - pointer.y) >= 7)
            suppressClick = startRuleDrag(source, id);
        if (!ruleDrag) return;
        ruleDrag.preview.style.left = Math.min(event.clientX + 12, window.innerWidth - ruleDrag.preview.offsetWidth - 6) + 'px';
        ruleDrag.preview.style.top = Math.min(event.clientY + 12, window.innerHeight - ruleDrag.preview.offsetHeight - 6) + 'px';
        showDropTarget(dropTarget(document.elementFromPoint(event.clientX, event.clientY), event.clientX));
    });
    source.addEventListener('pointerup', event => {
        if (pointer?.id !== event.pointerId) return;
        pointer = null;
        if (ruleDrag) dropRule(dropTarget(document.elementFromPoint(event.clientX, event.clientY), event.clientX));
    });
    source.addEventListener('lostpointercapture', () => {
        if (pointer) finishRuleDrag();
        pointer = null;
    });
    source.addEventListener('click', event => {
        if (!suppressClick || event.detail === 0) return;
        event.stopImmediatePropagation();
        suppressClick = false;
    }, true);
    return grip;
}

function dropTarget(element, x) {
    if (!ruleDrag || !element?.closest('#canvas-view') || state.workflowKey !== ruleDrag.workflowKey || state.busy) return null;
    const card = element.closest('.node');
    const rect = card?.getBoundingClientRect();
    return { card, after: rect && x >= rect.left + rect.width / 2 };
}

function showDropTarget(target) {
    clearDropMarker();
    if (!target) return;
    $('canvas-view').classList.add('rule-drop-active');
    const moving = workflow().ruleIds.includes(ruleDrag.id);
    $('canvas-hint').textContent = moving ? 'Drop to move rule' : 'Drop to add rule';
    if (!target.card || target.card.dataset.ruleId === ruleDrag.id) return;
    dropMarker = target.card;
    dropMarker.classList.add(target.after ? 'drop-after' : 'drop-before');
}

function dropRule(target) {
    const id = ruleDrag?.id;
    finishRuleDrag();
    if (!target || !id) return;
    placeRule(id, target.card?.dataset.ruleId, target.after);
}

function placeRule(id, targetId, after) {
    if (!workflow() || !rule(id) || targetId === id) return;
    const previous = workflow().ruleIds;
    const order = previous.filter(item => item !== id);
    const targetIndex = order.indexOf(targetId);
    order.splice(targetIndex < 0 ? order.length : targetIndex + Number(after), 0, id);
    if (order.length > 50) {
        feedback('A workflow can contain up to 50 rules.', 'danger');
        return;
    }
    if (order.length === previous.length && order.every((item, index) => item === previous[index])) return;

    state.selected = id;
    setWorkflow('ruleIds', order);
    drawProperties();
    feedback(previous.includes(id) ? 'Rule moved.' : 'Rule added to workflow.', 'success');
}

function drawConnections() {
    const diagram = $('diagram');
    const svg = $('connections');
    svg.replaceChildren();
    if ($('canvas-view').hidden || $('input-node').hidden) return;
    const bounds = diagram.getBoundingClientRect();
    const input = $('input-node').getBoundingClientRect();
    const startX = input.left + input.width / 2 - bounds.left;
    const startY = input.bottom - bounds.top;
    const cards = [...document.querySelectorAll('.node')];
    if (!cards.length) return;
    const pipe = document.createElementNS(svg.namespaceURI, 'path');
    const endY = cards[0].getBoundingClientRect().top - bounds.top;
    const middleY = (startY + endY) / 2;
    pipe.setAttribute('d', 'M ' + startX + ' ' + startY + ' V ' + middleY);
    svg.append(pipe);
    for (const card of cards) {
        const box = card.getBoundingClientRect();
        const endX = box.left + box.width / 2 - bounds.left;
        const path = document.createElementNS(svg.namespaceURI, 'path');
        path.setAttribute('d', 'M ' + startX + ' ' + middleY + ' H ' + endX + ' V ' + endY);
        if (card.classList.contains('match')) path.classList.add('match');
        svg.append(path);

        const port = document.createElementNS(svg.namespaceURI, 'circle');
        port.setAttribute('cx', endX);
        port.setAttribute('cy', endY - 1);
        port.setAttribute('r', 3.25);
        if (card.classList.contains('match')) port.classList.add('match');
        svg.append(port);
    }
}
new ResizeObserver(drawConnections).observe($('diagram'));

function textField(label, value, limit, commit) {
    const input = element('input', 'field-input');
    input.maxLength = limit;
    input.value = value ?? '';
    input.addEventListener('input', () => commit(input.value));
    return labeled(label, input);
}

function labeled(label, control) {
    const wrapper = element('label', 'field');
    wrapper.append(element('span', 'field-label', label), control);
    return wrapper;
}

function select(options, value, label, commit) {
    const control = element('select', 'field-input');
    control.setAttribute('aria-label', label);
    for (const [key, title] of options) {
        const option = element('option', '', title);
        option.value = key;
        control.append(option);
    }
    control.value = value;
    control.addEventListener('change', () => commit(control.value));
    return control;
}

function setWorkflow(field, value) {
    state.workflowDrafts.set(state.workflowKey, { ...workflow(), [field]: value });
    changed();
}

function setRule(field, value) {
    const updated = { ...currentRule(), [field]: value };
    if (state.selected === 'new-rule') state.pendingRule = updated;
    else state.ruleDrafts.set(state.selected, updated);
    changed();
}

const comparison = () => ({ field: '', type: 'number', operator: 'eq', value: 0 });

function sampleFields() {
    const fields = [];
    function collect(object, inputGroup, prefix = '') {
        if (!object || typeof object !== 'object' || Array.isArray(object)) return;
        for (const [key, value] of Object.entries(object)) {
            if (!/^[A-Za-z][A-Za-z0-9_]{0,39}$/.test(key)) continue;
            const field = prefix ? prefix + '.' + key : key;
            const type = typeof value;
            if (type in defaults) fields.push({ inputGroup, field, type });
            else if (value && type === 'object' && !Array.isArray(value)) {
                if (!inputGroup) collect(value, key);
                else if (field.split('.').length < 5) collect(value, inputGroup, field);
            }
        }
    }
    try {
        const input = JSON.parse($('sample').value);
        if (Array.isArray(input)) {
            for (const group of input) {
                const { name, parameters } = groupContents(group);
                if (typeof name === 'string' && /^[A-Za-z][A-Za-z0-9_]{0,39}$/.test(name)) collect(parameters, name);
            }
        } else {
            collect(input, null);
        }
    } catch {
        // A partially entered sample can still be edited.
    }
    return fields;
}

function drawCondition(condition, commit, depth = 1, remove) {
    const grouped = Array.isArray(condition.children);
    const container = element('div', 'condition' + (grouped ? ' group' : ''));
    const header = element('div', 'condition-header');
    if (grouped) {
        header.append(select([['and', 'ALL · AND'], ['or', 'ANY · OR']], condition.logic, 'Group logic',
            value => {
                condition = { ...condition, logic: value };
                commit(condition);
            }));
    } else {
        header.append(element('span', '', 'Comparison'));
    }

    if (remove) {
        const removeButton = button('', 'icon-button', remove, 'close');
        removeButton.setAttribute('aria-label', 'Remove condition');
        removeButton.title = 'Remove condition';
        header.append(removeButton);
    }

    container.append(header);
    if (grouped) {
        const children = element('div', 'condition-children');
        condition.children.forEach((child, index) => {
            const change = (next, render) => {
                condition = { ...condition, children: condition.children.map((item, i) => i === index ? next : item) };
                commit(condition, render);
            };
            const discard = () => {
                const remaining = condition.children.filter((_, i) => i !== index);
                commit(remaining.length === 1 ? remaining[0] : { ...condition, children: remaining }, true);
            };
            children.append(drawCondition(child, change, depth + 1, discard));
        });
        container.append(children);
        if (condition.children.length < 12) {
            container.append(button('Add comparison', 'text-button', () =>
                commit({ ...condition, children: [...condition.children, comparison()] }, true), 'plus'));
        }
        return container;
    }

    const inputs = element('div', 'condition-fields');
    const candidates = sampleFields();
    if (candidates.length) {
        const choices = [['', 'Choose a sample field'], ...candidates.map((field, index) => [String(index), fieldReference(field)])];
        inputs.append(select(choices, '', 'Choose a sample field', value => {
            if (value === '') return;
            const field = candidates[Number(value)];
            commit(condition.type === field.type ? { ...condition, ...field }
                : { ...condition, ...field, operator: 'eq', value: defaults[field.type] }, true);
        }));
    }
    inputs.append(textField('Input group (optional)', condition.inputGroup, 40, value => {
        condition = { ...condition, inputGroup: value || null };
        commit(condition);
    }));
    inputs.append(textField('Field', condition.field, 204, value => {
        condition = { ...condition, field: value };
        commit(condition);
    }));
    const pair = element('div', 'condition-pair');
    pair.append(
        labeled('Type', select([['number', 'Number'], ['string', 'Text'], ['boolean', 'Boolean']], condition.type, 'Value type', value =>
            commit({ ...condition, type: value, operator: 'eq', value: defaults[value] }, true))),
        labeled('Operator', select(Object.entries(operators).filter(([op]) => condition.type === 'number' || op === 'eq' || op === 'ne'),
            condition.operator, 'Comparison operator', value => {
                condition = { ...condition, operator: value };
                commit(condition);
            }))
    );
    inputs.append(pair);
    if (condition.type === 'boolean') {
        inputs.append(labeled('Value', select([['true', 'True'], ['false', 'False']], String(condition.value), 'Boolean value', value => {
            condition = { ...condition, value: value === 'true' };
            commit(condition);
        })));
    } else {
        const value = element('input', 'field-input');
        value.type = condition.type === 'number' ? 'number' : 'text';
        value.step = 'any';
        value.maxLength = 512;
        value.value = condition.value ?? '';
        value.addEventListener('input', () => {
            const updated = condition.type === 'number' ? (value.value === '' ? undefined : value.valueAsNumber) : value.value;
            condition = { ...condition, value: updated };
            commit(condition);
        });
        inputs.append(labeled('Value', value));
    }
    container.append(inputs);
    if (depth < 5) {
        container.append(button('Convert to group', 'text-button', () =>
            commit({ logic: 'and', children: [condition, comparison()] }, true), 'plus'));
    }
    return container;
}

function drawProperties() {
    const panel = $('properties');
    const actions = $('rule-actions');
    const oldScroll = panel.scrollTop;
    panel.replaceChildren();
    actions.replaceChildren();
    actions.hidden = true;
    if (state.selected === 'input') {
        panel.append(element('h3', '', 'Workflow input'), element('p', 'muted', 'Provide these fields in the sample JSON.'));
        const list = element('dl', 'input-list');
        for (const [name, { type }] of workflowFields()) {
            list.append(element('dt', '', name), element('dd', '', type));
        }
        if (!list.children.length) panel.append(element('p', 'muted', 'The current workflow has no input fields.'));
        panel.append(list);
    } else if (state.selected === 'workflow') {
        const draft = workflow();
        panel.append(element('h3', '', 'Workflow settings'));
        if (!draft) {
            panel.append(button('New workflow', 'button primary', newWorkflow, 'plus'));
            return;
        }
        panel.append(textField('Name', draft.name, 100, value => setWorkflow('name', value)),
            textField('Description', draft.description, 500, value => setWorkflow('description', value)));
        if (draft.id) panel.append(button('Delete workflow', 'button danger-button', deleteWorkflow, 'trash'));
        else panel.append(button('Discard draft', 'button secondary', deleteWorkflow));
    } else {
        const draft = currentRule();
        if (!draft) return;
        panel.append(element('h3', '', draft.id ? 'Rule properties' : 'New rule'));
        const result = resultFor(draft.id);
        if (result) {
            const detail = element('div', 'rule-result ' + resultType(result));
            detail.tabIndex = -1;
            detail.append(element('strong', '', resultLabel(result)));
            if (result.error || result.message) detail.append(element('span', '', result.error || result.message));
            panel.append(detail);
        }

        panel.append(textField('Name', draft.name, 100, value => setRule('name', value)),
            textField('Description', draft.description, 500, value => setRule('description', value)),
            textField('On match', draft.successEvent, 300, value => setRule('successEvent', value)),
            textField('On no match', draft.errorMessage, 300, value => setRule('errorMessage', value)),
            element('h4', '', 'Conditions'),
            drawCondition(draft.condition, (condition, render) => {
                setRule('condition', condition);
                if (render) drawProperties();
            }));
        actions.append(button(draft.id ? 'Save rule' : 'Create rule', 'button primary', saveRule, 'save'));
        if (draft.id && workflow()?.ruleIds.includes(draft.id)) {
            actions.append(button('Remove from workflow', 'text-button', () => removeAssociation(draft.id)));
            const order = workflow().ruleIds;
            if (order.length > 1) {
                const index = order.indexOf(draft.id);
                const controls = element('span', 'order-actions');
                for (const direction of [-1, 1]) {
                    const earlier = direction < 0;
                    const label = earlier ? 'Move rule earlier' : 'Move rule later';
                    const move = button('', 'icon-button ' + (earlier ? 'move-earlier' : 'move-later'), () => {
                        placeRule(draft.id, order[index + direction], !earlier);
                        const buttons = $('rule-actions').querySelectorAll('.order-actions button:not(:disabled)');
                        const next = Array.from(buttons).find(item => item.title === label) ?? buttons[0];
                        next?.focus();
                    }, 'arrow');
                    move.disabled = !order[index + direction];
                    move.title = label;
                    move.setAttribute('aria-label', label);
                    controls.append(move);
                }
                actions.append(controls);
            }
        } else if (draft.id && workflow()) {
            actions.append(button('Add to workflow', 'text-button', () => associate(draft.id), 'plus'));
        }
        if (draft.id) actions.append(button('Delete rule', 'text-button text-danger', deleteRule, 'trash'));
        else actions.append(button('Discard draft', 'text-button', discardNewRule));
        actions.hidden = false;
    }
    panel.scrollTop = oldScroll;
}

function matchingRow(result) {
    const row = button('', 'result-row ' + resultType(result), () => selectProperties(result.ruleId, true));
    const mark = element('span', 'result-mark');
    mark.append(icon(result.passed ? 'check' : result.error ? 'close' : 'rule'));
    const name = element('span', 'result-name');
    name.append(element('strong', '', result.ruleName));
    if (result.message || result.error) name.append(element('small', '', result.error || result.message));
    row.append(mark, name, element('span', 'result-pill', resultLabel(result)));
    return row;
}

function drawResults() {
    const count = state.results.filter(result => result.passed).length;
    $('result-count').textContent = state.ran ? count + ' matched · ' + state.results.length + ' evaluated' : '';
    const empty = state.ran ? 'This workflow has no rules to evaluate.' : 'Run a test to inspect each rule’s result.';
    $('results').replaceChildren(...(state.results.length ? state.results.map(matchingRow) :
        [element('p', 'results-empty', empty)]));
}

function associate(id) {
    if (!workflow() || workflow().ruleIds.includes(id)) return;
    placeRule(id);
    if (workflow().ruleIds.includes(id)) $('associate-dialog').close();
}

function removeAssociation(id) {
    setWorkflow('ruleIds', workflow().ruleIds.filter(item => item !== id));
    drawProperties();
}

function openAssociations() {
    const available = state.rules.filter(item => !workflow().ruleIds.includes(item.id));
    $('association-list').replaceChildren(...(available.length
        ? available.map(item => libraryItem(rule(item.id), 'rule', false, () => associate(item.id)))
        : [element('p', 'muted', 'No unassigned rules are available.')]));
    $('associate-dialog').showModal();
}

function upsert(collection, record) {
    const index = collection.findIndex(item => item.id === record.id);
    if (index < 0) collection.push(record);
    else collection[index] = record;
}

async function mutate(action) {
    if (state.busy) return;
    state.busy = true;
    const workspace = document.querySelector('.workspace');
    workspace.inert = true;
    try {
        await action();
    } catch (error) {
        failure(error);
    } finally {
        state.busy = false;
        workspace.inert = false;
    }
}

async function saveWorkflow() {
    const draft = workflow();
    if (!draft) return;
    await mutate(async () => {
        const result = await api('workflows' + (draft.id ? '/' + draft.id : ''), draft.id ? 'PUT' : 'POST', draft);
        state.workflowDrafts.delete(state.workflowKey);
        upsert(state.workflows, result);
        if (state.pendingAssociation === state.workflowKey) state.pendingAssociation = result.id;
        state.workflowKey = result.id;
        redraw();
        const hasDraftRules = result.ruleIds.some(id => state.ruleDrafts.has(id));
        feedback(hasDraftRules ? 'Workflow saved. Save edited rules from Properties.' : 'Workflow saved.', 'success');
    });
}

async function saveRule() {
    const draft = currentRule();
    if (!draft) return;
    await mutate(async () => {
        const result = await api('rules' + (draft.id ? '/' + draft.id : ''), draft.id ? 'PUT' : 'POST', draft);
        upsert(state.rules, result);
        if (draft.id) {
            state.ruleDrafts.delete(draft.id);
        } else {
            if (state.pendingAssociation) {
                const target = state.workflowDrafts.get(state.pendingAssociation) ??
                    state.workflows.find(item => item.id === state.pendingAssociation);
                if (target) state.workflowDrafts.set(state.pendingAssociation, { ...target, ruleIds: [...target.ruleIds, result.id] });
            }
            state.pendingRule = null;
            state.pendingAssociation = null;
        }
        state.selected = result.id;
        redraw();
        feedback('Rule saved.', 'success');
    });
}

function discardNewRule() {
    state.pendingRule = null;
    state.pendingAssociation = null;
    selectProperties('workflow');
}

async function deleteRule() {
    const draft = currentRule();
    if (!draft?.id || !confirm('Delete this rule?')) return;
    await mutate(async () => {
        await api('rules/' + draft.id, 'DELETE');
        state.rules = state.rules.filter(item => item.id !== draft.id);
        state.ruleDrafts.delete(draft.id);
        for (const [key, definition] of state.workflowDrafts) {
            if (definition.ruleIds.includes(draft.id))
                state.workflowDrafts.set(key, { ...definition, ruleIds: definition.ruleIds.filter(id => id !== draft.id) });
        }
        state.selected = 'workflow';
        redraw();
        feedback('Rule deleted.', 'success');
    });
}

async function deleteWorkflow() {
    const draft = workflow();
    if (draft.id && !confirm('Delete this workflow?')) return;
    await mutate(async () => {
        if (draft.id) {
            await api('workflows/' + draft.id, 'DELETE');
            state.workflows = state.workflows.filter(item => item.id !== draft.id);
        }
        if (state.pendingAssociation === state.workflowKey) state.pendingAssociation = null;
        state.workflowDrafts.delete(state.workflowKey);
        selectWorkflow(state.workflows[0]?.id ?? (state.workflowDrafts.has('new') ? 'new' : null));
        if (!workflow()) setView('canvas');
        feedback(draft.id ? 'Workflow deleted.' : 'Draft discarded.', 'success');
    });
}

function colorJson(text) {
    const pattern = /"(?:\\.|[^"\\])*"|\b(?:true|false|null)\b|-?\d+(?:\.\d+)?(?:[Ee][+-]?\d+)?/g;
    const content = document.createDocumentFragment();
    let end = 0;
    for (const match of text.matchAll(pattern)) {
        content.append(text.slice(end, match.index));
        end = match.index + match[0].length;
        const type = match[0][0] === '"' ? (/^\s*:/.test(text.slice(end)) ? 'key' : 'string') : 'literal';
        content.append(element('span', 'json-' + type, match[0]));
    }
    content.append(text.slice(end));
    return content;
}

let validationRequest = 0;
async function showJson(announce) {
    if (!workflow()) return;
    const request = ++validationRequest;
    const revision = state.revision;
    const isCurrent = () => revision === state.revision && request === validationRequest;
    $('copy-json').disabled = true;
    $('engine-json').textContent = 'Generating workflow…';
    try {
        const report = await api('workflows/validate', 'POST', preview());
        if (!isCurrent()) return;
        if (report.valid) $('engine-json').replaceChildren(colorJson(JSON.stringify(report.engineWorkflow, null, 2)));
        else $('engine-json').textContent = 'Resolve the validation issues to generate engine JSON.';
        $('copy-json').disabled = !report.valid;
        if (announce || !report.valid) {
            feedback(report.valid ? 'Workflow is valid.' : 'Workflow needs changes.',
                report.valid ? (report.warnings.length ? 'warning' : 'success') : 'danger',
                report.valid ? report.warnings : report.errors);
        }
    } catch (error) {
        if (!isCurrent()) return;
        $('engine-json').textContent = 'Could not generate engine JSON.';
        failure(error);
    }
}

function showSampleJson() {
    const input = $('sample').value;
    const viewer = $('sample-json');
    try {
        JSON.parse(input);
        viewer.replaceChildren(colorJson(input));
        $('copy-sample').disabled = false;
    } catch {
        viewer.textContent = input || 'Enter JSON in Sample input to see it here.';
        $('copy-sample').disabled = true;
    }
}

function setView(view) {
    for (const name of ['canvas', 'json', 'sample']) {
        $(name + '-view').hidden = name !== view;
        $(name + '-tab').setAttribute('aria-pressed', String(name === view));
    }
    if (view === 'json') showJson(false);
    if (view === 'sample') showSampleJson();
    if (view === 'canvas') requestAnimationFrame(drawConnections);
}

let testRequest = 0;
async function runTest() {
    if (!workflow()) return;
    setTestOpen(true);
    const request = ++testRequest;
    const revision = state.revision;
    const isCurrent = () => state.revision === revision && request === testRequest;
    state.results = [];
    state.ran = false;
    drawResults();
    drawCanvas();
    drawProperties();
    const input = $('sample').value;
    try {
        JSON.parse(input);
    } catch {
        feedback('Enter valid JSON in Sample input.', 'danger');
        return;
    }
    feedback('Evaluating workflow…');
    try {
        // Keep the original numeric and property tokens for server-side input validation.
        const payload = '{"workflow":' + JSON.stringify(preview()) + ',"input":' + input + '}';
        const report = await api('workflows/evaluate', 'POST', payload);
        if (!isCurrent()) return;
        state.results = report.results;
        state.ran = true;
        feedback(report.errors.length ? 'Some rules could not be evaluated.' : '',
            report.errors.length ? 'danger' : '', report.errors);
        drawCanvas();
        drawResults();
        drawProperties();
    } catch (error) {
        if (!isCurrent()) return;
        if (error.payload?.errors?.length) feedback('Evaluation could not run.', 'danger', error.payload.errors);
        else failure(error);
    }
}

function setTestOpen(open) {
    $('test-body').hidden = !open;
    $('test-resizer').hidden = !open;
    $('toggle-test').setAttribute('aria-expanded', String(open));
    $('toggle-test').setAttribute('aria-label', open ? 'Collapse test panel' : 'Expand test panel');
    document.dispatchEvent(new Event('studio-test-panel-toggle'));
}

function groupContents(item) {
    const members = Object.entries(item ?? {});
    return {
        name: members.find(([key]) => key.toLowerCase() === 'inputrulename')?.[1],
        parameters: members.find(([key]) => key.toLowerCase() === 'parameters')?.[1]
    };
}

let cases = [];
let caseDraft;

function caseGroup(name, values) {
    const parameters = values && typeof values === 'object' && !Array.isArray(values) ? Object.entries(values) : [];
    return { name, fields: parameters.map(([key, value]) => ({ key, value: JSON.stringify(value) })) };
}

function caseMessage(message = '', error = false) {
    const notice = $('case-feedback');
    notice.hidden = !message;
    notice.classList.toggle('error', error);
    notice.textContent = message;
}

function setCaseDraft(saved) {
    let input = saved?.input;
    caseMessage();
    if (!saved) {
        try {
            input = JSON.parse($('sample').value);
        } catch {
            input = {};
            caseMessage('The sample JSON is incomplete. Start with an empty test case or complete the sample first.', true);
        }
    }
    const grouped = Array.isArray(input) && input.length > 0;
    caseDraft = {
        id: saved?.id,
        grouped,
        groups: grouped ? input.map(item => {
            const { name, parameters } = groupContents(item);
            return caseGroup(name ?? '', parameters);
        }) : [caseGroup('', input)]
    };
    $('case-name').value = saved?.name ?? '';
    $('case-delete').hidden = !saved;
    drawCaseGroups();
}

function populateCaseList(selected = '') {
    const options = [['', 'New from current input'], ...cases.map(item => [item.id, item.name])];
    const control = $('case-list');
    control.replaceChildren(...options.map(([id, name]) => {
        const option = element('option', '', name);
        option.value = id;
        return option;
    }));
    control.value = selected;
}

function drawCaseGroups() {
    $('case-add-group').querySelector('span').textContent = caseDraft.grouped ? 'Add input group' : 'Use named groups';
    $('case-add-group').disabled = caseDraft.groups.length >= 32;
    const sections = caseDraft.groups.map((group, groupIndex) => {
        const section = element('section', 'case-group');
        if (caseDraft.grouped) {
            const heading = element('div', 'case-group-heading');
            heading.append(textField('Input group name', group.name, 40, value => { group.name = value; }));
            if (caseDraft.groups.length > 1) {
                heading.append(caseRemove('Remove input group', () => {
                    caseDraft.groups.splice(groupIndex, 1);
                    drawCaseGroups();
                }));
            }
            section.append(heading);
        }
        for (const [index, field] of group.fields.entries()) {
            const row = element('div', 'case-field');
            const value = element('textarea', 'field-input');
            value.rows = 1;
            value.spellcheck = false;
            value.value = field.value;
            value.addEventListener('input', () => { field.value = value.value; });
            row.append(textField('Parameter', field.key, 100, key => { field.key = key; }),
                labeled('JSON value', value), caseRemove('Remove parameter', () => {
                    group.fields.splice(index, 1);
                    drawCaseGroups();
                }));
            section.append(row);
        }
        section.append(button('Add parameter', 'text-button', () => {
            group.fields.push({ key: '', value: '""' });
            drawCaseGroups();
            $('case-groups').children[groupIndex].querySelector('.case-field:last-of-type input')?.focus();
        }, 'plus'));
        return section;
    });
    $('case-groups').replaceChildren(...sections);
}

function caseRemove(label, action) {
    const control = button('', 'icon-button', action, 'close');
    control.title = label;
    control.setAttribute('aria-label', label);
    return control;
}

function caseInput() {
    const names = new Set();
    const groups = caseDraft.groups.map(group => {
        const keys = new Set();
        const values = group.fields.map(field => {
            if (!field.key.trim() || keys.has(field.key)) throw new Error('Give each parameter a unique name within its group.');
            keys.add(field.key);
            try {
                JSON.parse(field.value);
            } catch {
                throw new Error('Enter a JSON value for ' + field.key + '. Put text inside double quotes.');
            }
            return JSON.stringify(field.key) + ': ' + field.value;
        });
        const parameters = '{' + values.join(', ') + '}';
        if (!caseDraft.grouped) return parameters;
        if (!/^[A-Za-z][A-Za-z0-9_]{0,39}$/.test(group.name) || names.has(group.name.toLowerCase()))
            throw new Error('Use a unique input group name that starts with a letter and contains only letters, digits or underscores.');
        names.add(group.name.toLowerCase());
        return '  {"InputRuleName": ' + JSON.stringify(group.name) + ', "Parameters": ' + parameters + '}';
    });
    return caseDraft.grouped ? '[\n' + groups.join(',\n') + '\n]' : groups[0];
}

function useCaseInput(input) {
    $('sample').value = input;
    $('sample').dispatchEvent(new Event('input'));
    $('test-cases-dialog').close();
}

async function openTestCases() {
    const dialog = $('test-cases-dialog');
    try {
        cases = await api('test-cases');
        populateCaseList();
        setCaseDraft();
        if (!dialog.open) dialog.showModal();
    } catch (error) {
        failure(error);
    }
}

async function changeSavedCases(action) {
    const dialog = $('test-cases-dialog');
    if (dialog.inert) return;
    dialog.inert = true;
    try {
        await action();
    } catch (error) {
        caseMessage(error.payload?.errors?.map(issue => issue.message).join(' ') || error.message, true);
    } finally {
        dialog.inert = false;
    }
}

$('open-test-cases').addEventListener('click', openTestCases);
$('case-list').addEventListener('change', () => setCaseDraft(cases.find(item => item.id === $('case-list').value)));
$('case-add-group').addEventListener('click', () => {
    if (!caseDraft.grouped) {
        caseDraft.grouped = true;
        caseDraft.groups[0].name = 'input1';
    } else {
        let number = caseDraft.groups.length + 1;
        while (caseDraft.groups.some(group => group.name.toLowerCase() === 'input' + number)) number++;
        caseDraft.groups.push(caseGroup('input' + number, {}));
    }
    drawCaseGroups();
});
$('case-use').addEventListener('click', () => {
    try {
        useCaseInput(caseInput());
    } catch (error) {
        caseMessage(error.message, true);
    }
});
$('case-save').addEventListener('click', () => changeSavedCases(async () => {
    const name = $('case-name').value.trim();
    if (!name) throw new Error('Enter a name for this test case.');
    const input = caseInput();
    const saved = await api('test-cases' + (caseDraft.id ? '/' + caseDraft.id : ''), caseDraft.id ? 'PUT' : 'POST',
        '{"name":' + JSON.stringify(name) + ',"input":' + input + '}');
    upsert(cases, saved);
    caseDraft.id = saved.id;
    $('case-delete').hidden = false;
    populateCaseList(saved.id);
    caseMessage('Test case saved.');
}));
$('case-delete').addEventListener('click', () => {
    if (!confirm('Delete this test case?')) return;
    changeSavedCases(async () => {
        await api('test-cases/' + caseDraft.id, 'DELETE');
        cases = cases.filter(item => item.id !== caseDraft.id);
        populateCaseList();
        setCaseDraft();
        caseMessage('Test case deleted.');
    });
});

$('new-workflow').addEventListener('click', newWorkflow);
document.addEventListener('keydown', event => {
    if (event.key === 'Escape' && ruleDrag) finishRuleDrag();
});
$('new-rule').addEventListener('click', () => newRule(false));
$('save-workflow').addEventListener('click', saveWorkflow);
$('validate').addEventListener('click', () => showJson(true));
$('workflow-settings').addEventListener('click', () => selectProperties('workflow'));
$('input-node').addEventListener('click', () => selectProperties('input'));
$('associate').addEventListener('click', openAssociations);
$('create-associated').addEventListener('click', () => {
    $('associate-dialog').close();
    newRule(true);
});
$('canvas-tab').addEventListener('click', () => setView('canvas'));
$('json-tab').addEventListener('click', () => setView('json'));
$('sample-tab').addEventListener('click', () => setView('sample'));
async function copyJson(viewer, label) {
    try {
        await navigator.clipboard.writeText(viewer.textContent);
        feedback(label + ' copied.', 'success');
    } catch {
        feedback('Select the JSON to copy it from the viewer.', 'warning');
    }
}
$('copy-json').addEventListener('click', () => copyJson($('engine-json'), 'Rules JSON'));
$('copy-sample').addEventListener('click', () => copyJson($('sample-json'), 'Sample data'));
$('edit-sample').addEventListener('click', () => {
    setTestOpen(true);
    $('sample').focus();
});
$('toggle-test').addEventListener('click', () => setTestOpen($('test-body').hidden));
$('run-test').addEventListener('click', runTest);
$('generate-sample').addEventListener('click', () => {
    fillSample();
    changed();
    drawProperties();
});
$('sample').addEventListener('input', () => {
    const hadResult = state.ran;
    state.revision++;
    state.results = [];
    state.ran = false;
    if (hadResult) {
        drawCanvas();
        drawResults();
    }
    drawProperties();
    feedback('');
    if (!$('sample-view').hidden) showSampleJson();
    if (!$('json-view').hidden && $('copy-json').disabled) showJson(false);
});
window.addEventListener('beforeunload', event => {
    if (state.workflowDrafts.size || state.ruleDrafts.size || state.pendingRule) event.preventDefault();
});

async function initialize() {
    drawHeader();
    try {
        [state.workflows, state.rules] = await Promise.all([api('workflows'), api('rules')]);
        selectWorkflow(state.workflows[0]?.id ?? null);
        document.dispatchEvent(new Event('studio-ready'));
    } catch (error) {
        $('workflow-title').textContent = 'Workspace unavailable';
        failure(error);
    }
}

initialize();
