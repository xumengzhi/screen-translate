"""Experimental M2M100 worker. One UTF-8 JSON array in, one ordered array out."""

import ctypes
import json
import re
import sys
from collections import Counter
from pathlib import Path

import ctranslate2
import sentencepiece


KANA = re.compile(r"[ぁ-ゖァ-ヺｦ-ﾝ]")
HAN = re.compile(r"[\u3400-\u9fff]")
SHORTCUT = re.compile(r"(?:Ctrl|Shift|Alt|Win)(?:\s*\+\s*[A-Za-z0-9]+)+")
CODE = re.compile(r"^\s*(?:[{}<>]|(?:import|def|return|function|const|var|let|class)\s)|[{};]\s*$|=>|==|::")
# Validate protected strings after translation. Never cover a source line with
# a model result that silently changed an identifier, a number or a link.
PROTECTED = re.compile(
    r"https?://[A-Za-z0-9._~:/?#@!$&*+,;=%-]*[A-Za-z0-9_~/#=%-]"
    r"|(?:Ctrl|Shift|Alt|Win)(?:\+[A-Za-z0-9]+)+"
    r"|[A-Za-z0-9_-]+\.[A-Za-z]{1,8}(?![A-Za-z])"
    r"|0[xX][0-9a-fA-F]+|[A-Za-z]+-\d+|\d+(?:[.,]\d+)?%?"
)


def source_language(text):
    """Only claim Japanese with script evidence. Shared Han labels are ambiguous."""
    if CODE.search(text):
        return None
    if KANA.search(text):
        return "ja"
    if HAN.search(text):
        return None
    return "en" if re.search("[a-zA-Z]", PROTECTED.sub("", text)) else None


def simplified(text):
    # The model has just one Chinese target. Normalize locally using Windows NLS.
    map_string = ctypes.windll.kernel32.LCMapStringEx
    args = ("zh-CN", 0x02000000, text, -1)  # LCMAP_SIMPLIFIED_CHINESE
    size = map_string(*args, None, 0, None, None, 0)
    if size:
        result = ctypes.create_unicode_buffer(size)
        if map_string(*args, result, size, None, None, 0):
            return result.value
    return ""


def safe_translation(source, translated):
    if not HAN.search(translated) or KANA.search(translated):
        return source
    # Only repair spacing, and still verify every key against the original.
    translated = SHORTCUT.sub(lambda m: re.sub(r"\s+", "", m[0]), translated)
    if Counter(PROTECTED.findall(source)) != Counter(PROTECTED.findall(translated)):
        return source
    return simplified(translated) or source


class BilingualModel:
    def __init__(self, directory, threads=2):
        directory = Path(directory)
        self.tokenizer = sentencepiece.SentencePieceProcessor(
            model_file=str(directory / "sentencepiece.bpe.model")
        )
        self.engine = ctranslate2.Translator(
            str(directory), device="cpu", intra_threads=threads, compute_type="int8"
        )

    def translate(self, requests, beam=3):
        if not requests:
            return []
        tokens = [
            [f"__{language}__", *self.tokenizer.encode(text, out_type=str), "</s>"]
            for language, text in requests
        ]
        outputs = self.engine.translate_batch(
            tokens, target_prefix=[["__zh__"] for _ in tokens],
            beam_size=beam, max_batch_size=16, max_decoding_length=256
        )
        translations = []
        for result in outputs:
            sequence = result.hypotheses[0]
            if not sequence or sequence[0] != "__zh__":
                raise ValueError("Unexpected M2M100 target token")
            translations.append(self.tokenizer.decode(sequence[1:]).strip())
        return translations


def main():
    lines = json.load(sys.stdin)
    indices = []
    requests = []
    for i, text in enumerate(lines):
        language = source_language(text)
        if language:
            indices.append(i)
            requests.append((language, text))
    if requests:
        outputs = BilingualModel("model").translate(requests)
        for i, output in zip(indices, outputs, strict=True):
            lines[i] = safe_translation(lines[i], output)
    json.dump(lines, sys.stdout)


if __name__ == "__main__":
    main()
