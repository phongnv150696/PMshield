'use strict';

// Talks to the PowerShell registry helper (registry.ps1) in batches so we only spawn
// one process per chunk instead of thousands of `reg query` calls.

const path = require('path');
const fs = require('fs');
const os = require('os');
const { spawn } = require('child_process');

const HELPER = path.join(__dirname, 'registry.ps1');
const DETECT_CHUNK_SIZE = 2500;
const DELETE_CHUNK_SIZE = 700;

function runHelper(payload, timeoutMs = 120000) {
    return new Promise((resolve) => {
        let inputFile;
        try {
            inputFile = path.join(os.tmpdir(), `ps_reg_${process.pid}_${Date.now()}_${Math.random().toString(36).slice(2)}.json`);
            fs.writeFileSync(inputFile, JSON.stringify(payload), 'utf8');
        } catch (e) {
            return resolve({ ok: false, results: [], error: e.message });
        }
        const cleanup = () => { try { fs.unlinkSync(inputFile); } catch (e) {} };
        let done = false;
        const finish = (val) => {
            if (done) return;
            done = true;
            cleanup();
            resolve(val);
        };
        let ps;
        try {
            ps = spawn('powershell.exe', [
                '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
                '-File', HELPER, '-InputFile', inputFile
            ], { windowsHide: true });
        } catch (e) {
            return finish({ ok: false, results: [], error: e.message });
        }
        let stdout = '';
        let stderr = '';
        ps.stdout.setEncoding('utf8');
        ps.stderr.setEncoding('utf8');
        ps.stdout.on('data', d => { stdout += d; });
        ps.stderr.on('data', d => { stderr += d; });
        const timer = setTimeout(() => {
            try { ps.kill(); } catch (e) {}
            finish({ ok: false, results: [], error: 'Registry helper timeout' });
        }, timeoutMs);
        ps.on('error', (err) => { clearTimeout(timer); finish({ ok: false, results: [], error: err.message }); });
        ps.on('close', () => {
            clearTimeout(timer);
            try {
                let text = stdout.trim();
                if (text.charCodeAt(0) === 0xFEFF) text = text.slice(1).trim();
                const s = text.indexOf('{');
                const e = text.lastIndexOf('}');
                if (s < 0 || e < s) return finish({ ok: false, results: [], error: 'Bad registry helper output' });
                const parsed = JSON.parse(text.slice(s, e + 1));
                let results = parsed.results;
                if (results === undefined || results === null) results = [];
                if (!Array.isArray(results)) results = [results];
                finish({ ok: !!parsed.ok, results: results.map(v => !!v), error: parsed.error || '' });
            } catch (err) {
                finish({ ok: false, results: [], error: err.message + (stderr ? ' :: ' + stderr.slice(0, 200) : '') });
            }
        });
    });
}

async function runChunked(action, items, extra, onChunk) {
    const results = new Array(items.length).fill(false);
    const chunkSize = action === 'detect' ? DETECT_CHUNK_SIZE : DELETE_CHUNK_SIZE;
    for (let offset = 0; offset < items.length; offset += chunkSize) {
        const chunk = items.slice(offset, offset + chunkSize);
        const payload = Object.assign({ action }, extra || {});
        payload[action === 'detect' ? 'keys' : 'items'] = chunk;
        const res = await runHelper(payload);
        for (let i = 0; i < chunk.length; i++) {
            results[offset + i] = !!(res.ok && res.results && res.results[i]);
        }
        if (typeof onChunk === 'function') {
            try { onChunk(offset + chunk.length, items.length, res); } catch (e) {}
        }
    }
    return results;
}

function detectRegistryKeys(keys, onChunk) {
    return runChunked('detect', keys, {}, onChunk);
}

function deleteRegistryItems(items, exclusions, onChunk) {
    return runChunked('delete', items, { exclusions: exclusions || [] }, onChunk);
}

module.exports = { detectRegistryKeys, deleteRegistryItems, runHelper };
