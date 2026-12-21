"""Run with the conversion venv. Compare a diagnostic subset, without any downloads."""

import json
from pathlib import Path

import sentencepiece
import torch
from transformers import AutoTokenizer, M2M100ForConditionalGeneration


ROOT = Path(__file__).resolve().parents[1]
LAB = ROOT / "artifacts/benchmarks/bilingual"
MODEL = LAB / "translation-runtime/model"


def main():
    torch.set_num_threads(2)
    report = json.loads((LAB / "measured.json").read_text(encoding="utf-8"))
    vocabulary = json.loads((MODEL / "shared_vocabulary.json").read_text(encoding="utf-8"))
    tokenizer = AutoTokenizer.from_pretrained(LAB / "upstream", local_files_only=True)
    sp = sentencepiece.SentencePieceProcessor(model_file=str(MODEL / "sentencepiece.bpe.model"))
    for lang in ("en", "ja", "zh"):
        assert vocabulary[tokenizer.get_lang_id(lang)] == f"__{lang}__"
    sources = [row for row in report["rows"] if "raw" in row]
    assert len(sources) == 24
    for row in sources:
        lang, source = row["route"], row["expected"]
        tokenizer.src_lang = lang
        actual = [vocabulary[i] for i in tokenizer.encode(source)]
        assert actual == [f"__{lang}__", *sp.encode(source, out_type=str), "</s>"], row["id"]
    print("24 token sequences match the source tokenizer")

    model = M2M100ForConditionalGeneration.from_pretrained(
        LAB / "upstream", weights_only=True, local_files_only=True
    ).eval()
    assert model.dtype == torch.float32
    results = []
    with torch.inference_mode():
        for row in sources:
            if row["id"] not in {"EN02", "EN03", "EN04", "EN09", "JA02", "JA06", "JA08", "JA09"}:
                continue
            tokenizer.src_lang = row["route"]
            generated = model.generate(
                **tokenizer(row["expected"], return_tensors="pt"),
                forced_bos_token_id=tokenizer.get_lang_id("zh"), num_beams=3, max_new_tokens=256,
            )
            output = tokenizer.decode(generated[0], skip_special_tokens=True)
            results.append({"id": row["id"], "reference": output})
            print(row["id"], "match" if output == row["raw"] else "differs", output)
    (LAB / "reference.json").write_text(json.dumps(results, ensure_ascii=False), encoding="utf-8")


if __name__ == "__main__":
    main()
