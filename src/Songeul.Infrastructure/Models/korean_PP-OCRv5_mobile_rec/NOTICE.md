# korean_PP-OCRv5_mobile_rec (ONNX)

- 원본: PaddlePaddle/PaddleOCR `korean_PP-OCRv5_mobile_rec` (https://github.com/PaddlePaddle/PaddleOCR)
- ONNX 변환본: Hugging Face `monkt/paddleocr-onnx` `languages/korean/rec.onnx`, `dict.txt`
- 라이선스: Apache License 2.0 (같은 폴더의 `LICENSE`)
- SHA-256
  - `rec.onnx` 322f140154c820fcb83c3d24cfe42c9ec70dd1a1834163306a7338136e4f1eaa
  - `dict.txt` a88071c68c01707489baa79ebe0405b7beb5cca229f4fc94cc3ef992328802d7
- 입력: `x` [N, 3, 48, W] RGB, (v/255 − 0.5)/0.5. 출력: [N, T, 11947] CTC, 0 = blank, 1..11945 = dict 줄, 11946 = 공백.

앱은 학습지의 식별 칸(학번·학년·반·번호·이름)을 이 모델로 PC 안에서만 읽는다. 외부로 보내지 않는다.
