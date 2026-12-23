// Small native helper for the macOS app. Compiled once by install.sh:
//
//     swiftc -O wt_helper.swift -o wt-helper
//
// It only looks at the game from the outside:
//
//     wt-helper state
//         Prints which app is in front, how long the keyboard/mouse have been idle, and the
//         War Thunder window(s) (id, title, size) - the same things the Dock and Mission Control know.
//
//     wt-helper ocr <image> [<x> <y> <width> <height> <zoom>]
//         Reads the text in a picture with Apple's built-in, offline text recognition (Vision).
//         With a rectangle it reads just that part, enlarged, and reports single words.
//
// Output is one line of JSON. Nothing is sent to the game and nothing leaves the Mac.

import AppKit
import CoreGraphics
import Foundation
import Vision

func printJSON(_ object: Any) {
    if let data = try? JSONSerialization.data(withJSONObject: object, options: []),
       let text = String(data: data, encoding: .utf8) {
        print(text)
    } else {
        print("{}")
    }
}

func isGame(_ owner: String, _ title: String) -> Bool {
    let o = owner.lowercased()
    let t = title.lowercased()
    return o.contains("war thunder") || o.contains("warthunder") || o == "aces" || t.hasPrefix("war thunder")
}

func number(_ value: Any?) -> Double {
    return (value as? NSNumber)?.doubleValue ?? 0
}

func state() {
    var result: [String: Any] = [:]
    let front = NSWorkspace.shared.frontmostApplication
    let frontName = front?.localizedName ?? ""
    let frontPid = Int(front?.processIdentifier ?? 0)
    result["front"] = frontName

    // Seconds since any keyboard / mouse / trackpad input, system-wide.
    if let anyInput = CGEventType(rawValue: UInt32.max) {
        result["idle"] = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: anyInput)
    } else {
        result["idle"] = 0
    }

    var windows: [[String: Any]] = []
    var gameFront = isGame(frontName, "")
    let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
    if let list = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] {
        for window in list {
            if Int(number(window[kCGWindowLayer as String])) != 0 { continue }
            let owner = window[kCGWindowOwnerName as String] as? String ?? ""
            // The title is only visible once Screen Recording has been allowed.
            let title = window[kCGWindowName as String] as? String ?? ""
            if !isGame(owner, title) { continue }
            let bounds = window[kCGWindowBounds as String] as? [String: Any] ?? [:]
            let width = number(bounds["Width"])
            let height = number(bounds["Height"])
            if width < 400 || height < 300 { continue }
            let pid = Int(number(window[kCGWindowOwnerPID as String]))
            if pid == frontPid { gameFront = true }
            windows.append([
                "id": Int(number(window[kCGWindowNumber as String])),
                "owner": owner,
                "title": title,
                "width": width,
                "height": height,
                "front": pid == frontPid,
            ])
        }
    }
    result["gameFront"] = gameFront
    result["windows"] = windows
    printJSON(result)
}

func ocr(path: String, crop: CGRect?, zoom: CGFloat) {
    guard let source = CGImageSourceCreateWithURL(URL(fileURLWithPath: path) as CFURL, nil),
          let full = CGImageSourceCreateImageAtIndex(source, 0, nil) else {
        printJSON(["error": "cannot read image"])
        return
    }
    var image = full
    var offsetX: CGFloat = 0
    var offsetY: CGFloat = 0
    var scale: CGFloat = 1
    let words = crop != nil

    if let area = crop {
        let bounded = area.intersection(CGRect(x: 0, y: 0, width: full.width, height: full.height))
        if bounded.width >= 8, bounded.height >= 8, let piece = full.cropping(to: bounded) {
            offsetX = bounded.origin.x
            offsetY = bounded.origin.y
            scale = max(1, zoom)
            let w = Int(bounded.width * scale)
            let h = Int(bounded.height * scale)
            if let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                       space: CGColorSpaceCreateDeviceRGB(),
                                       bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) {
                context.interpolationQuality = .high
                context.draw(piece, in: CGRect(x: 0, y: 0, width: w, height: h))
                if let enlarged = context.makeImage() {
                    image = enlarged
                } else {
                    image = piece
                    scale = 1
                }
            } else {
                image = piece
                scale = 1
            }
        }
    }

    let request = VNRecognizeTextRequest()
    request.recognitionLevel = .accurate
    request.usesLanguageCorrection = false   // vehicle names are not dictionary words
    request.recognitionLanguages = ["en-US"]
    let handler = VNImageRequestHandler(cgImage: image, options: [:])
    do {
        try handler.perform([request])
    } catch {
        printJSON(["error": "text recognition failed: \(error.localizedDescription)"])
        return
    }

    let imageWidth = CGFloat(image.width)
    let imageHeight = CGFloat(image.height)
    var lines: [[String: Any]] = []

    // Vision measures from the bottom-left corner in fractions of the picture;
    // the app wants pixels of the original picture measured from the top-left.
    func add(_ text: String, _ box: CGRect) {
        lines.append([
            "t": text,
            "x": Double(box.minX * imageWidth / scale + offsetX),
            "y": Double((1 - box.maxY) * imageHeight / scale + offsetY),
            "w": Double(box.width * imageWidth / scale),
            "h": Double(box.height * imageHeight / scale),
        ])
    }

    let observations = (request.results as? [VNRecognizedTextObservation]) ?? []
    for observation in observations {
        guard let candidate = observation.topCandidates(1).first else { continue }
        let text = candidate.string
        if !words {
            add(text, observation.boundingBox)
            continue
        }
        // One entry per space-separated word, each with its own box.
        var start: String.Index? = nil
        var index = text.startIndex
        while true {
            let atEnd = index == text.endIndex
            if atEnd || text[index] == " " {
                if let wordStart = start {
                    let range = wordStart..<index
                    var box: CGRect? = nil
                    do { box = try candidate.boundingBox(for: range)?.boundingBox } catch { box = nil }
                    add(String(text[range]), box ?? observation.boundingBox)
                    start = nil
                }
                if atEnd { break }
            } else if start == nil {
                start = index
            }
            index = text.index(after: index)
        }
    }
    printJSON(["width": full.width, "height": full.height, "lines": lines])
}

let arguments = CommandLine.arguments
if arguments.count >= 2 && arguments[1] == "state" {
    state()
} else if arguments.count >= 3 && arguments[1] == "ocr" {
    var crop: CGRect? = nil
    var zoom: CGFloat = 1
    if arguments.count >= 8,
       let x = Double(arguments[3]), let y = Double(arguments[4]),
       let w = Double(arguments[5]), let h = Double(arguments[6]), let z = Double(arguments[7]) {
        crop = CGRect(x: x, y: y, width: w, height: h)
        zoom = CGFloat(z)
    }
    ocr(path: arguments[2], crop: crop, zoom: zoom)
} else {
    FileHandle.standardError.write("usage: wt-helper state | wt-helper ocr <image> [x y width height zoom]\n".data(using: .utf8)!)
    exit(2)
}
