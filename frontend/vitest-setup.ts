import '@testing-library/jest-dom/vitest';

// jsdom has no Web Animations API; the keyed reorder animation (animate:reorder) calls it.
if (typeof Element.prototype.getAnimations !== 'function') {
	Element.prototype.getAnimations = () => [];
}
