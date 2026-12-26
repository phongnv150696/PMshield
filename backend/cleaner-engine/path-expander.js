'use strict';

// Expands %EnvVar% tokens and wildcard path segments for Winapp2 rules.
// Ported from FluentCleaner.Core (Services/PathExpander.cs) - MIT License.
// Extra safety: reparse points / symlinks are never followed while resolving wildcards.

const fs = require('fs');
const path = require('path');
const os = require('os');

function escapeRegExp(s) {
    return String(s).replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

// Windows-style wildcard match (* and ?), case-insensitive, whole string.
function wildcardToRegExp(pattern) {
    if (pattern === '*.*' || pattern === '*' || pattern === '*.*.*') return /^.*$/i;
    let re = '';
    for (const ch of String(pattern)) {
        if (ch === '*') re += '.*';
        else if (ch === '?') re += '.';
        else re += escapeRegExp(ch);
    }
    return new RegExp('^' + re + '$', 'i');
}

function wildcardMatch(pattern, name) {
    return wildcardToRegExp(pattern).test(String(name || ''));
}

function buildVarMap(env) {
    const map = new Map();
    const add = (name, value) => {
        if (!value) return;
        const clean = String(value).replace(/[\\/]+$/, '');
        if (clean) map.set('%' + name.toLowerCase() + '%', clean);
    };
    const e = env || process.env;
    const home = e.USERPROFILE || os.homedir();
    const appData = e.APPDATA || (home ? path.join(home, 'AppData', 'Roaming') : '');
    const localAppData = e.LOCALAPPDATA || (home ? path.join(home, 'AppData', 'Local') : '');
    add('AppData', appData);
    add('LocalAppData', localAppData);
    if (localAppData) add('LocalLowAppData', path.resolve(localAppData, '..', 'LocalLow'));
    add('ProgramFiles', e.ProgramFiles || e.PROGRAMFILES || 'C:\\Program Files');
    add('ProgramFiles(x86)', e['ProgramFiles(x86)'] || 'C:\\Program Files (x86)');
    add('ProgramFilesX86', e['ProgramFiles(x86)'] || e['ProgramFiles(X86)'] || 'C:\\Program Files (x86)');
    add('ProgramData', e.ProgramData || e.PROGRAMDATA || 'C:\\ProgramData');
    add('CommonAppData', e.ProgramData || e.PROGRAMDATA || 'C:\\ProgramData');
    add('UserProfile', home);
    add('Documents', path.join(home, 'Documents'));
    add('Desktop', path.join(home, 'Desktop'));
    add('Music', path.join(home, 'Music'));
    add('Pictures', path.join(home, 'Pictures'));
    add('Videos', path.join(home, 'Videos'));
    const winDir = e.SystemRoot || e.windir || 'C:\\Windows';
    add('SystemRoot', winDir);
    add('WinDir', winDir);
    add('System', path.join(winDir, 'System32'));
    add('SystemX86', e.SystemRoot ? path.join(e.SystemRoot, 'SysWOW64') : 'C:\\Windows\\SysWOW64');
    add('Temp', e.TEMP || e.TMP || os.tmpdir());
    add('Tmp', e.TMP || e.TEMP || os.tmpdir());
    add('SystemDrive', (e.SystemDrive || winDir.slice(0, 2) || 'C:').replace(/[\\/]+$/, ''));
    return map;
}

class PathExpander {
    constructor(env) {
        this.env = env || process.env;
        this.vars = buildVarMap(this.env);
        this.varKeys = [...this.vars.keys()].sort((a, b) => b.length - a.length);
        this.envLower = new Map();
        for (const k of Object.keys(this.env)) {
            if (this.env[k] !== undefined) this.envLower.set(k.toLowerCase(), String(this.env[k]));
        }
    }

    expandVariables(rawPath) {
        let p = String(rawPath || '');
        // 1) known Winapp2 aliases (case-insensitive, longest keys first so %ProgramFiles(x86)% wins)
        for (const key of this.varKeys) {
            if (!p.toLowerCase().includes(key)) continue;
            const val = this.vars.get(key);
            let out = '';
            let pos = 0;
            const lower = p.toLowerCase();
            while (true) {
                const idx = lower.indexOf(key, pos);
                if (idx < 0) { out += p.slice(pos); break; }
                out += p.slice(pos, idx) + val;
                pos = idx + key.length;
            }
            p = out;
        }
        // 2) remaining %VAR% tokens from the real environment
        p = p.replace(/%([^%]+)%/g, (m, name) => {
            const v = this.envLower.get(String(name).toLowerCase());
            return v !== undefined && v !== '' ? v : m;
        });
        // 3) bare drive "C:" means "current dir of drive C" to Windows - make it "C:\"
        if (/^[A-Za-z]:$/.test(p)) p += '\\';
        return p;
    }

    resolvePaths(rawPath) {
        const results = [];
        const seen = new Set();
        const push = (p) => {
            const key = p.toLowerCase();
            if (seen.has(key)) return;
            seen.add(key);
            results.push(p);
        };
        const run = (expanded) => {
            for (const r of resolveRecursive(expanded)) push(r);
        };
        run(this.expandVariables(rawPath));
        // Winapp2 uses %ProgramFiles% for both 32-bit and 64-bit locations
        if (/%ProgramFiles%/i.test(String(rawPath))) {
            const alt = String(rawPath).replace(/%ProgramFiles%/gi, '%ProgramFiles(x86)%');
            run(this.expandVariables(alt));
        }
        return results;
    }
}

function isReparseOrLink(fullPath) {
    try {
        const st = fs.lstatSync(fullPath);
        return st.isSymbolicLink();
    } catch (e) {
        return true;
    }
}

function resolveRecursive(p) {
    const out = [];
    const parts = String(p).split(/[\\/]+/);
    // keep leading empty segment for UNC-free absolute Windows paths like "C:\..."
    let wcIdx = -1;
    for (let i = 0; i < parts.length; i++) {
        if (/[*?]/.test(parts[i])) { wcIdx = i; break; }
    }
    if (wcIdx < 0) {
        out.push(p);
        return out;
    }
    const baseParts = parts.slice(0, wcIdx);
    let basePath = baseParts.join('\\');
    if (!basePath) {
        // wildcard is the first segment: anchor at drive root
        const m = /^[A-Za-z]:/.exec(p);
        basePath = m ? m[0] + '\\' : '';
    }
    const wildcard = parts[wcIdx];
    const remaining = parts.slice(wcIdx + 1);
    if (!basePath) return out;
    let names;
    try { names = fs.readdirSync(basePath); } catch (e) { return out; }
    const rx = wildcardToRegExp(wildcard);
    for (const name of names) {
        if (!rx.test(name)) continue;
        const full = path.join(basePath, name);
        if (remaining.length === 0) {
            out.push(full);
        } else {
            let st;
            try { st = fs.lstatSync(full); } catch (e) { continue; }
            if (st.isSymbolicLink() || !st.isDirectory()) continue;
            out.push(...resolveRecursive(path.join(full, remaining.join('\\'))));
        }
    }
    return out;
}

module.exports = { PathExpander, wildcardToRegExp, wildcardMatch, isReparseOrLink };
