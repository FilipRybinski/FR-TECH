// Pre-commit (Husky): lint and format the staged frontend files only.
// Files go in chunks: one command with hundreds of absolute paths exceeds the
// Windows command-line limit ("The command line is too long").
const CHUNK = 40;

/** One command per chunk of files, each file quoted. */
const chunked = (command) => (files) => {
  const commands = [];
  for (let i = 0; i < files.length; i += CHUNK) {
    const chunk = files.slice(i, i + CHUNK).map((file) => `"${file}"`);
    commands.push(`${command} ${chunk.join(' ')}`);
  }
  return commands;
};

export default {
  '*.{ts,mts,mjs,html}': [
    chunked('eslint --fix --no-warn-ignored'),
    chunked('prettier --write --ignore-unknown'),
  ],
  '*.{json,css,md,yml,yaml}': chunked('prettier --write --ignore-unknown'),
};
