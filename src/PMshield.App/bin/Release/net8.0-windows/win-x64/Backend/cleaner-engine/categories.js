'use strict';

// Maps Winapp2 LangSecRef codes to friendly category names.
// Ported from FluentCleaner.Core (Services/CategoryResolver.cs) - MIT License.

const CATEGORIES = {
    3006: { name: 'Microsoft Edge', order: 5 },
    3021: { name: 'Applications', order: 15 },
    3022: { name: 'Internet', order: 20 },
    3023: { name: 'Multimedia', order: 25 },
    3024: { name: 'Utilities', order: 35 },
    3025: { name: 'Windows', order: 1 },
    3026: { name: 'Mozilla Firefox', order: 60 },
    3027: { name: 'Opera', order: 70 },
    3028: { name: 'Safari', order: 80 },
    3029: { name: 'Google Chrome', order: 90 },
    3030: { name: 'Thunderbird', order: 100 },
    3031: { name: 'Microsoft Store', order: 110 },
    3033: { name: 'Vivaldi', order: 130 },
    3034: { name: 'Brave', order: 140 },
    3035: { name: 'Opera GX', order: 150 },
    3036: { name: 'Spotify', order: 160 },
    3037: { name: 'Avast Secure Browser', order: 170 },
    3038: { name: 'AVG Secure Browser', order: 180 },
    3039: { name: 'Arc', order: 190 },
    3040: { name: 'iTunes', order: 200 },
    3042: { name: 'WhatsApp', order: 210 },
    3043: { name: 'Norton Secure Browser', order: 220 },
    3044: { name: 'Avira Secure Browser', order: 230 }
};

// Vietnamese display labels for known categories (the raw English names remain stable keys).
const VI_LABELS = {
    'Windows': 'Hệ thống Windows',
    'Applications': 'Ứng dụng',
    'Internet': 'Internet',
    'Multimedia': 'Đa phương tiện',
    'Utilities': 'Tiện ích',
    'Microsoft Store': 'Microsoft Store',
    'Games': 'Trò chơi',
    'Other Applications': 'Ứng dụng khác',
    'Storage (by Windows)': 'Dọn dẹp bằng Windows'
};

function resolveCategory(entry) {
    let name = 'Other Applications';
    let order = 2000;
    if (entry.langSecRef && CATEGORIES[entry.langSecRef]) {
        name = CATEGORIES[entry.langSecRef].name;
        order = CATEGORIES[entry.langSecRef].order;
    } else if (entry.section && String(entry.section).trim()) {
        name = String(entry.section).trim();
        order = entry.volumeCache ? 2 : 1000;
    }
    const label = VI_LABELS[name] || name;
    // group browsers visually right after "Internet": anything mapped order 5..230 that's not core Windows
    return { key: name, label, order };
}

module.exports = { resolveCategory, CATEGORIES, VI_LABELS };
