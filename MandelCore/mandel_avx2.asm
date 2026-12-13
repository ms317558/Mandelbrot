; ============================================================================
; mandel_avx2.asm  -  x64 MASM, AVX2: 4 pixels (4 doubles in a ymm) at a time
; ----------------------------------------------------------------------------
; RenderMandelbrotAvx2: same contract and BIT-FOR-BIT the same buffer as
; RenderMandelbrotCpp / RenderMandelbrotAsm. Every lane does exactly the scalar
; operations in the scalar order (see mandel.asm), and again no FMA.
;
; What is new compared to the scalar version:
;   - 4 neighbouring pixels of a row iterate together. Each lane has a bit in the
;     "active" mask; a lane that fails x^2 + y^2 <= 4 drops out FOR GOOD (its
;     count stops), the others go on. The loop ends when no lane is active.
;   - The last chunk of a row may have fewer than 4 pixels. Lanes past the end
;     of the row start inactive and are not stored (masked store), so nothing is
;     written outside the buffer and any width >= 2 works.
;
; The caller must check that the CPU supports AVX2.
;
;   rcx = buffer   edx = width   r8d = height   xmm3 = xMin
;   [rsp+40] xMax, [rsp+48] yMin, [rsp+56] maxIter   (offsets at entry)
;
; Register use (only volatile general registers -> nothing to push):
;   r10 = write pointer   r9d = j (row)   r11d = i (first column of the chunk)
;   ecx = pixels left in the row / lanes in this chunk   eax = iterations left
;   ymm6 = xMin   ymm7 = step   xmm8 = yMax   ymm9 = 4.0   (same in every lane)
;   ymm10 = cIm   ymm11 = cRe   ymm12 = active mask (4 qwords)
;   xmm13 = store mask (4 dwords)   ymm5 = n (4 qword counters)
;   ymm0 = x      ymm1 = y      ymm2 = x^2    ymm3 = y^2     ymm4 = temp
; xmm6-xmm13 are non-volatile -> saved in the prologue.
; ============================================================================

LOCALS_SZ   EQU 8 * 16 + 8              ; xmm6-xmm13 save area, +8 keeps rsp 16-aligned

ARG_XMAX    EQU LOCALS_SZ + 40          ; 5th argument
ARG_YMIN    EQU LOCALS_SZ + 48          ; 6th argument
ARG_MAXITER EQU LOCALS_SZ + 56          ; 7th argument

.const
LaneIdx     DD 0, 1, 2, 3               ; column offset of each lane

.code

RenderMandelbrotAvx2 PROC FRAME
        sub     rsp, LOCALS_SZ
        .allocstack LOCALS_SZ
        vmovaps [rsp + 0],   xmm6
        .savexmm128 xmm6,  0
        vmovaps [rsp + 16],  xmm7
        .savexmm128 xmm7,  16
        vmovaps [rsp + 32],  xmm8
        .savexmm128 xmm8,  32
        vmovaps [rsp + 48],  xmm9
        .savexmm128 xmm9,  48
        vmovaps [rsp + 64],  xmm10
        .savexmm128 xmm10, 64
        vmovaps [rsp + 80],  xmm11
        .savexmm128 xmm11, 80
        vmovaps [rsp + 96],  xmm12
        .savexmm128 xmm12, 96
        vmovaps [rsp + 112], xmm13
        .savexmm128 xmm13, 112
        .endprolog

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
        vaddsd  xmm8, xmm1, QWORD PTR [rsp + ARG_YMIN]

        ; ---- copy the per-image constants into all 4 lanes ------------------
        vbroadcastsd ymm6, xmm3             ; xMin
        vbroadcastsd ymm7, xmm0             ; step
        mov     rax, 4010000000000000h      ; 4.0 as an IEEE-754 double
        vmovq   xmm9, rax
        vbroadcastsd ymm9, xmm9

        ; ---- for (j = 0; j < height; j++) -----------------------------------
        xor     r9d, r9d
RowLoop:
        cmp     r9d, r8d
        jge     Done

        ; cIm = yMax - j * step   (once per row, then into all lanes)
        vcvtsi2sd xmm4, xmm4, r9d
        vmulsd  xmm4, xmm4, xmm7
        vsubsd  xmm4, xmm8, xmm4
        vbroadcastsd ymm10, xmm4

        ; ---- for (i = 0; i < width; i += 4) ------------------------------
        xor     r11d, r11d
ColLoop:
        mov     ecx, edx
        sub     ecx, r11d                   ; pixels left in this row
        jle     NextRow

        ; lane k is real when k < pixels left
        vmovd   xmm13, ecx
        vpbroadcastd xmm13, xmm13
        vpcmpgtd xmm13, xmm13, XMMWORD PTR [LaneIdx]    ; store mask
        vpmovsxdq ymm12, xmm13                          ; active mask, widened to the double lanes

        ; cRe = xMin + (i + k) * step
        vmovd   xmm4, r11d
        vpbroadcastd xmm4, xmm4
        vpaddd  xmm4, xmm4, XMMWORD PTR [LaneIdx]
        vcvtdq2pd ymm11, xmm4
        vmulpd  ymm11, ymm11, ymm7
        vaddpd  ymm11, ymm11, ymm6

        vxorpd  ymm0, ymm0, ymm0            ; x = 0
        vxorpd  ymm1, ymm1, ymm1            ; y = 0
        vpxor   ymm5, ymm5, ymm5            ; n = 0
        mov     eax, DWORD PTR [rsp + ARG_MAXITER]
        test    eax, eax
        jle     Store                       ; maxIter <= 0 -> every n stays 0
IterLoop:
        vmulpd  ymm2, ymm0, ymm0            ; x^2
        vmulpd  ymm3, ymm1, ymm1            ; y^2
        vaddpd  ymm4, ymm2, ymm3            ; x^2 + y^2

        ; 12h = LE_OQ: all-ones where sum <= 4, zero where not (also for NaN, like C++)
        vcmppd  ymm4, ymm4, ymm9, 12h
        vandpd  ymm12, ymm12, ymm4          ; an escaped lane never becomes active again
        vptest  ymm12, ymm12
        jz      Store                       ; every lane escaped
        vpsubq  ymm5, ymm5, ymm12           ; n++ in the active lanes (mask is -1 there)

        ; xNew = (x^2 - y^2) + cRe ; y = (2 * x) * y + cIm
        ; Escaped lanes keep computing garbage - harmless, their n is frozen.
        vsubpd  ymm2, ymm2, ymm3
        vaddpd  ymm2, ymm2, ymm11
        vaddpd  ymm0, ymm0, ymm0
        vmulpd  ymm0, ymm0, ymm1
        vaddpd  ymm1, ymm0, ymm10           ; y = new y
        vmovapd ymm0, ymm2                  ; x = new x
        dec     eax
        jnz     IterLoop                    ; stop after maxIter updates

Store:
        ; 4 qword counters -> 4 ints (low half of each qword)
        vextracti128 xmm4, ymm5, 1
        vshufps xmm4, xmm5, xmm4, 88h
        vpmaskmovd XMMWORD PTR [r10], xmm13, xmm4       ; writes only the real lanes

        mov     eax, 4
        cmp     ecx, eax
        cmovg   ecx, eax                    ; lanes used = min(pixels left, 4)
        lea     r10, [r10 + rcx * 4]
        add     r11d, ecx
        jmp     ColLoop

NextRow:
        inc     r9d
        jmp     RowLoop

Done:
        vzeroupper                          ; back to SSE code without a transition penalty
        vmovaps xmm6,  [rsp + 0]
        vmovaps xmm7,  [rsp + 16]
        vmovaps xmm8,  [rsp + 32]
        vmovaps xmm9,  [rsp + 48]
        vmovaps xmm10, [rsp + 64]
        vmovaps xmm11, [rsp + 80]
        vmovaps xmm12, [rsp + 96]
        vmovaps xmm13, [rsp + 112]
        add     rsp, LOCALS_SZ
        ret
RenderMandelbrotAvx2 ENDP

END
