; ============================================================================
; mandel_avx512.asm  -  x64 MASM, AVX-512F: 8 pixels (8 doubles in a zmm) at a time
; ----------------------------------------------------------------------------
; RenderMandelbrotAvx512: same contract and BIT-FOR-BIT the same buffer as the
; other renderers. Same idea as mandel_avx2.asm, but the lane masks live in the
; AVX-512 mask registers:
;   k1 = lanes still iterating (a lane that escapes drops out for good)
;   k2 = lanes that are real pixels (the last chunk of a row may have fewer than 8)
;
; Only AVX-512F instructions are used. The caller must check that the CPU
; supports AVX-512F.
;
;   rcx = buffer   edx = width   r8d = height   xmm3 = xMin
;   [rsp+40] xMax, [rsp+48] yMin, [rsp+56] maxIter
;
; Register use - everything here is volatile (rax, rcx, rdx, r8-r11, zmm0-zmm5,
; zmm16-zmm31, k1-k2), so this is a leaf function with no prologue at all:
;   r10 = write pointer   r9d = j (row)   r11d = i (first column of the chunk)
;   ecx = pixels left in the row / lanes in this chunk   eax = iterations left
;   zmm16 = xMin   zmm17 = step   xmm18 = yMax   zmm19 = 4.0   zmm20 = cIm
;   zmm21 = cRe    zmm22 = 1 (qwords)            zmm23 = lane index (dwords)
;   zmm0 = x   zmm1 = y   zmm2 = x^2   zmm3 = y^2   zmm4 = temp   zmm5 = n (qwords)
; ============================================================================

ARG_XMAX    EQU 40                      ; 5th argument
ARG_YMIN    EQU 48                      ; 6th argument
ARG_MAXITER EQU 56                      ; 7th argument

.const
LaneIdx16   DD 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15    ; only 0-7 are used

.code

RenderMandelbrotAvx512 PROC
        mov     r10, rcx                    ; buffer

        ; ---- step = (xMax - xMin) / (width - 1) -----------------------------
        vmovsd  xmm0, QWORD PTR [rsp + ARG_XMAX]
        vsubsd  xmm0, xmm0, xmm3
        lea     eax, [rdx - 1]              ; width - 1 (only the low 32 bits are used)
        vcvtsi2sd xmm1, xmm1, eax
        vdivsd  xmm0, xmm0, xmm1

        ; ---- yMax = step * (height - 1) + yMin ------------------------------
        lea     eax, [r8 - 1]               ; height - 1
        vcvtsi2sd xmm1, xmm1, eax
        vmulsd  xmm1, xmm1, xmm0
        vaddsd  xmm18, xmm1, QWORD PTR [rsp + ARG_YMIN]

        ; ---- copy the per-image constants into all 8 lanes ------------------
        vbroadcastsd zmm16, xmm3            ; xMin
        vbroadcastsd zmm17, xmm0            ; step
        mov     rax, 4010000000000000h      ; 4.0 as an IEEE-754 double
        vpbroadcastq zmm19, rax
        mov     eax, 1
        vpbroadcastq zmm22, rax
        vmovdqu32 zmm23, ZMMWORD PTR [LaneIdx16]

        ; ---- for (j = 0; j < height; j++) -----------------------------------
        xor     r9d, r9d
RowLoop:
        cmp     r9d, r8d
        jge     Done

        ; cIm = yMax - j * step   (once per row, then into all lanes)
        vcvtsi2sd xmm4, xmm4, r9d
        vmulsd  xmm4, xmm4, xmm17
        vsubsd  xmm4, xmm18, xmm4
        vbroadcastsd zmm20, xmm4

        ; ---- for (i = 0; i < width; i += 8) ------------------------------
        xor     r11d, r11d
ColLoop:
        mov     ecx, edx
        sub     ecx, r11d                   ; pixels left in this row
        jle     NextRow
        mov     eax, 8
        cmp     ecx, eax
        cmovg   ecx, eax                    ; lanes used = min(pixels left, 8)

        mov     eax, 1
        shl     eax, cl
        dec     eax                         ; one bit per used lane
        kmovw   k1, eax                     ; lanes still iterating
        kmovw   k2, k1                      ; lanes to store

        ; cRe = xMin + (i + k) * step
        vpbroadcastd zmm4, r11d
        vpaddd  zmm4, zmm4, zmm23
        vcvtdq2pd zmm21, ymm4
        vmulpd  zmm21, zmm21, zmm17
        vaddpd  zmm21, zmm21, zmm16

        vpxorq  zmm0, zmm0, zmm0            ; x = 0
        vpxorq  zmm1, zmm1, zmm1            ; y = 0
        vpxorq  zmm5, zmm5, zmm5            ; n = 0
        mov     eax, DWORD PTR [rsp + ARG_MAXITER]
        test    eax, eax
        jle     Store                       ; maxIter <= 0 -> every n stays 0
IterLoop:
        vmulpd  zmm2, zmm0, zmm0            ; x^2
        vmulpd  zmm3, zmm1, zmm1            ; y^2
        vaddpd  zmm4, zmm2, zmm3            ; x^2 + y^2

        ; 12h = LE_OQ: sum <= 4 (false for NaN, like C++). The {k1} write mask ANDs the
        ; result with the old k1, so an escaped lane never becomes active again.
        vcmppd  k1 {k1}, zmm4, zmm19, 12h
        kortestw k1, k1
        jz      Store                       ; every lane escaped
        vpaddq  zmm5 {k1}, zmm5, zmm22      ; n++ in the active lanes only

        ; xNew = (x^2 - y^2) + cRe ; y = (2 * x) * y + cIm
        ; Escaped lanes keep computing garbage - harmless, their n is frozen.
        vsubpd  zmm2, zmm2, zmm3
        vaddpd  zmm2, zmm2, zmm21
        vaddpd  zmm0, zmm0, zmm0
        vmulpd  zmm0, zmm0, zmm1
        vaddpd  zmm1, zmm0, zmm20           ; y = new y
        vmovapd zmm0, zmm2                  ; x = new x
        dec     eax
        jnz     IterLoop                    ; stop after maxIter updates

Store:
        vpmovqd ymm4, zmm5                  ; 8 qword counters -> 8 ints
        vmovdqu32 ZMMWORD PTR [r10] {k2}, zmm4          ; writes only the real lanes

        lea     r10, [r10 + rcx * 4]
        add     r11d, ecx
        jmp     ColLoop

NextRow:
        inc     r9d
        jmp     RowLoop

Done:
        vzeroupper                          ; back to SSE code without a transition penalty
        ret
RenderMandelbrotAvx512 ENDP

END
