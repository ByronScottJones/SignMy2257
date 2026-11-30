import js from "@eslint/js";
import globals from "globals";

export default [
    { ignores: ["**/bin/**", "**/obj/**", "**/node_modules/**", "wwwroot/**", "Data/**", "logs/**", "assets/**"] },
    js.configs.recommended,
    {
        // Served as classic scripts, so nothing is imported or exported.
        files: ["src/SignMy2257.Web/wwwroot/**/*.js"],
        languageOptions: { sourceType: "script", globals: globals.browser },
    },
    {
        files: ["tests/scripts/**/*.js", "*.config.js"],
        languageOptions: { sourceType: "module", globals: { ...globals.browser, ...globals.node } },
    },
];
