// Minimal WebGL2 browser bridge for Blazor WebAssembly.
// All stroke logic, geometry triangulation, color math, tools, and state live in C#.
window.artAttackWebGL = (() => {
    const contexts = new Map();

    const VS_SOURCE = `#version 300 es
        in vec2 a_position;
        in vec4 a_color;
        out vec4 v_color;
        void main() {
            gl_Position = vec4(a_position, 0.0, 1.0);
            v_color = a_color;
        }`;

    const FS_SOURCE = `#version 300 es
        precision mediump float;
        in vec4 v_color;
        out vec4 outColor;
        void main() {
            outColor = v_color;
        }`;

    const VS_FALLBACK = `
        attribute vec2 a_position;
        attribute vec4 a_color;
        varying vec4 v_color;
        void main() {
            gl_Position = vec4(a_position, 0.0, 1.0);
            v_color = a_color;
        }`;

    const FS_FALLBACK = `
        precision mediump float;
        varying vec4 v_color;
        void main() {
            gl_FragColor = v_color;
        }`;

    function compileShader(gl, type, source) {
        const shader = gl.createShader(type);
        gl.shaderSource(shader, source);
        gl.compileShader(shader);
        if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) {
            console.error("WebGL shader error:", gl.getShaderInfoLog(shader));
            gl.deleteShader(shader);
            return null;
        }
        return shader;
    }

    function initCanvas(canvasId) {
        const canvas = document.getElementById(canvasId);
        if (!canvas) return "None";

        let isWebGL2 = true;
        let gl = canvas.getContext("webgl2", { antialias: true, preserveDrawingBuffer: true });
        if (!gl) {
            isWebGL2 = false;
            gl = canvas.getContext("webgl", { antialias: true, preserveDrawingBuffer: true });
        }
        if (!gl) return "Unsupported";

        const vs = compileShader(gl, gl.VERTEX_SHADER, isWebGL2 ? VS_SOURCE : VS_FALLBACK);
        const fs = compileShader(gl, gl.FRAGMENT_SHADER, isWebGL2 ? FS_SOURCE : FS_FALLBACK);
        const program = gl.createProgram();
        gl.attachShader(program, vs);
        gl.attachShader(program, fs);
        gl.linkProgram(program);

        const buffer = gl.createBuffer();
        const posLoc = gl.getAttribLocation(program, "a_position");
        const colorLoc = gl.getAttribLocation(program, "a_color");

        contexts.set(canvasId, { canvas, gl, program, buffer, posLoc, colorLoc });
        return isWebGL2 ? "WebGL2" : "WebGL1";
    }

    function renderVertices(canvasId, vertexBytes, bgR, bgG, bgB) {
        const ctx = contexts.get(canvasId);
        if (!ctx) return;

        const { canvas, gl, program, buffer, posLoc, colorLoc } = ctx;
        const dpr = window.devicePixelRatio || 1;
        const displayW = Math.max(1, Math.floor(canvas.clientWidth * dpr));
        const displayH = Math.max(1, Math.floor(canvas.clientHeight * dpr));
        if (canvas.width !== displayW || canvas.height !== displayH) {
            canvas.width = displayW;
            canvas.height = displayH;
        }

        gl.viewport(0, 0, canvas.width, canvas.height);
        gl.clearColor(bgR, bgG, bgB, 1.0);
        gl.clear(gl.COLOR_BUFFER_BIT);

        if (!vertexBytes || vertexBytes.byteLength === 0) return;

        const floats = new Float32Array(
            vertexBytes.buffer,
            vertexBytes.byteOffset,
            vertexBytes.byteLength / 4
        );
        const vertexCount = Math.floor(floats.length / 6);
        if (vertexCount === 0) return;

        gl.useProgram(program);
        gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
        gl.bufferData(gl.ARRAY_BUFFER, floats, gl.DYNAMIC_DRAW);

        const stride = 6 * 4;
        gl.enableVertexAttribArray(posLoc);
        gl.vertexAttribPointer(posLoc, 2, gl.FLOAT, false, stride, 0);

        gl.enableVertexAttribArray(colorLoc);
        gl.vertexAttribPointer(colorLoc, 4, gl.FLOAT, false, stride, 2 * 4);

        gl.enable(gl.BLEND);
        gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
        gl.drawArrays(gl.TRIANGLES, 0, vertexCount);
    }

    function getCanvasRect(canvasId) {
        const canvas = document.getElementById(canvasId);
        if (!canvas) return { left: 0, top: 0, width: 1, height: 1 };
        const r = canvas.getBoundingClientRect();
        return { left: r.left, top: r.top, width: Math.max(1, r.width), height: Math.max(1, r.height) };
    }

    function disposeCanvas(canvasId) {
        contexts.delete(canvasId);
    }

    return {
        initCanvas,
        renderVertices,
        getCanvasRect,
        disposeCanvas,
        copyText: (text) => navigator.clipboard?.writeText(text),
        storageGet: (k) => localStorage.getItem(k),
        storageSet: (k, v) => localStorage.setItem(k, v),
        storageRemove: (k) => localStorage.removeItem(k)
    };
})();
