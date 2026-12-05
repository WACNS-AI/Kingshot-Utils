// The aurora stands still for a visitor who asked their device to save data (the CSS stills it for reduced motion on its own).
// Everything else about the aurora is CSS: this file only sets data-aurora="still" on <html>.
const connection = navigator.connection;
if (connection && connection.saveData) {
    document.documentElement.setAttribute("data-aurora", "still");
}
