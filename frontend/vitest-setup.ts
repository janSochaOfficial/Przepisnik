import '@testing-library/jest-dom/vitest';

// jsdom has no Web Animations API; the keyed reorder animation (animate:reorder) calls it.
// Node-environment test files have no `Element` at all, so the check comes first.
if (typeof Element !== 'undefined' && typeof Element.prototype.getAnimations !== 'function') {
	Element.prototype.getAnimations = () => [];
}
