"""Translate one UTF-8 JSON array of OCR lines with the bundled local model."""

import json
import sys

import ctranslate2
import sentencepiece


def main():
    lines = json.load(sys.stdin)
    text_indices = [index for index, line in enumerate(lines) if line.strip()]
    if not text_indices:
        json.dump(lines, sys.stdout)
        return

    tokenizer = sentencepiece.SentencePieceProcessor(model_file="model/sentencepiece.model")
    translator = ctranslate2.Translator("model", device="cpu", intra_threads=2)
    tokens = tokenizer.encode([lines[index] for index in text_indices], out_type=str)
    results = translator.translate_batch(tokens, max_batch_size=32, beam_size=3)
    for index, result in zip(text_indices, results, strict=True):
        lines[index] = tokenizer.decode(result.hypotheses[0]).replace("\u2581", " ").strip()
    json.dump(lines, sys.stdout)


if __name__ == "__main__":
    main()
