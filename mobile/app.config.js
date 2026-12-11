const fs = require('node:fs');

/**
 * app.json'a Firebase dosyasını ekler. `google-services.json` depoda DEĞİLDİR (depo herkese açık):
 * bilgisayarda mobile/ altında durur, bulut derlemede (EAS) `GOOGLE_SERVICES_JSON` dosya değişkeninden gelir.
 * Dosya yoksa uygulama yine açılır, yalnızca push çalışmaz.
 */
module.exports = ({ config }) => {
  const file = process.env.GOOGLE_SERVICES_JSON ?? './google-services.json';
  const exists = fs.existsSync(require('node:path').resolve(__dirname, file));
  return {
    ...config,
    android: { ...config.android, ...(exists ? { googleServicesFile: file } : {}) },
  };
};
