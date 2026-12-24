# Meloday Engine vocabulary

The vocabulary maps sound-analysis embeddings to words for mood, energy, genre, instruments, vocals and listening moments. It also supplies aliases for description search.

## Files

- `vocabulary.json`: labels, groups, prompt templates and aliases.
- `build.ps1`: restores the pinned text encoder and builds the descriptor asset.
- `quantize.py`: converts the text encoder to the pinned 8-bit model used by the app.
- `src/MelodayMusic.App/Assets/Engine/descriptors.json`: generated label vectors and source hashes.

The app verifies the descriptor asset against `SoundVocabulary.AssetHash`. Downloaded models and the Python environment are kept in the Git-ignored `model` folder.

## Runtime

CLAP maps audio and text into 512-dimensional vectors. The app compares each analysed song with the vocabulary's text vectors, calibrates the scores against the current library and groups the results into confidences.

Search matches labels and aliases before passing unknown phrases to the local text encoder. Negation reverses a word's contribution. Artist, album and song matches remain separate from description search.

The results appear in Sound Fingerprint, description search, mixes and radio. Labels are estimates; rare sounds, voice qualities and ambiguous phrases can be misclassified.

## Rebuilding

After editing `vocabulary.json`, run:

```powershell
./tools/engine/vocabulary/build.ps1
```

Review the resulting descriptors and update the pinned asset hash when accepting the change. The build records model, tokenizer and vocabulary hashes so the asset can be checked against its inputs.

`tools/engine/download.ps1` restores the runtime models. It verifies pinned checksums and prepares the text model in an isolated Python environment.

## Licensing

Model sources and licences are listed in [THIRD-PARTY-NOTICES.txt](../../../src/MelodayMusic.App/Assets/THIRD-PARTY-NOTICES.txt). Preserve the bundled licence files when redistributing the models or generated assets.
